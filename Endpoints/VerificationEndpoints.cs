using System.ComponentModel.DataAnnotations;
using System.Net;
using CodeVerifier.Gateway;
using CodeVerifier.Models;
using CodeVerifier.Verification;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

public record StartRequest(string Phone, string? Email = null, string? Name = null);
public record CheckRequest(string Code);

public static class VerificationEndpoints
{
    private const int MaxAttempts = 5;

    public static void MapVerification(this WebApplication app)
    {
        app.MapPost("/verification", StartAsync);
        app.MapPost("/verification/{id:guid}/check", CheckAsync);
        app.MapGet("/verification/{id:guid}", GetAsync);
        app.MapDelete("/verification/{id:guid}", RevokeAsync);
        app.MapGet("/messages", GetMessagesAsync);
    }

    private static async Task<IResult> StartAsync(
        StartRequest request,
        AppDbContext db,
        GatewayClient gateway,
        IOptions<GatewayOptions> settings,
        ILogger<GatewayClient> logger,
        CancellationToken ct)
    {
        if (!PhoneNumber.TryNormalize(request.Phone, out var phone))
            return Results.BadRequest(new { message = "Очікується номер у форматі +380XXXXXXXXX." });

        if (!string.IsNullOrWhiteSpace(request.Email) &&
            !new EmailAddressAttribute().IsValid(request.Email))
            return Results.BadRequest(new { message = "Некоректний email." });

        if (request.Name is { Length: > 50 })
            return Results.BadRequest(new { message = "Ім'я не може бути довшим за 50 символів." });

        var now = DateTime.UtcNow;
        var recent = await db.Verifications
            .Where(v => v.Phone == phone && v.CreatedAt > now.AddHours(-1))
            .Select(v => v.CreatedAt)
            .ToListAsync(ct);

        if (recent.Count >= 5 || recent.Any(created => created > now.AddMinutes(-1)))
            return Results.Json(new { message = "Зачекайте перед повторним запитом." }, statusCode: 429);

        var options = settings.Value;
        var verification = new PhoneVerification
        {
            Phone = phone,
            Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            Name = string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim(),
            CreatedAt = now,
            ExpiresAt = now.AddSeconds(options.TtlSeconds)
        };

        var code = OwnCode.Create(options.CodeLength);
        verification.CodeHash = OwnCode.Hash(verification.Id, code);

        try
        {
            var ability = await gateway.CheckSendAbilityAsync(phone, ct);

            var sent = await gateway.SendVerificationMessageAsync(new SendRequest(
                phone,
                ability.RequestId,
                options.CodeLength,
                options.TtlSeconds,
                verification.Id.ToString(),
                CallbackUrl(options),
                options.SenderUsername,
                code), ct);

            logger.LogInformation("Telegram код відправлено. request_id={RequestId}", sent.RequestId);

            verification.Channel = Channel.Telegram;
            verification.RequestId = sent.RequestId;
            verification.DeliveryStatus = sent.DeliveryStatus?.Status;
        }
        catch (Exception error) when (CanFallBack(error, ct))
        {
            logger.LogWarning("Telegram недоступний, надсилаємо у Viber. {Reason}", error.Message);

            verification.Channel = Channel.Viber;
            db.OutgoingMessages.Add(new OutgoingMessage
            {
                Channel = "viber",
                Recipient = phone,
                Text = $"Код підтвердження: {code}"
            });
        }

        db.Verifications.Add(verification);
        await db.SaveChangesAsync(ct);

        return Results.Accepted($"/verification/{verification.Id}",
            new { verification.Id, verification.Channel, verification.ExpiresAt });
    }

    private static bool CanFallBack(Exception error, CancellationToken ct) => error switch
    {
        GatewayException gateway => gateway.Error != "ACCESS_TOKEN_INVALID",
        HttpRequestException => true,
        OperationCanceledException => !ct.IsCancellationRequested, 
        _ => false
    };

    private static string? CallbackUrl(GatewayOptions options) =>
        string.IsNullOrEmpty(options.PublicUrl) ? null : $"{options.PublicUrl}/webhooks/telegram-gateway";

    private static async Task<IResult> CheckAsync(
        Guid id,
        CheckRequest request,
        AppDbContext db,
        CancellationToken ct)
    {
        if (request.Code is not { Length: >= 4 and <= 8 } code || !code.All(char.IsAsciiDigit))
            return Results.BadRequest(new { message = "Код складається з 4–8 цифр." });

        var now = DateTime.UtcNow;
        var counted = await db.Verifications
            .Where(v => v.Id == id && v.VerifiedAt == null && v.ExpiresAt > now && v.Attempts < MaxAttempts)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Attempts, v => v.Attempts + 1), ct);

        var verification = await db.Verifications.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, ct);
        if (verification is null)
            return Results.NotFound();

        if (counted == 0)
            return verification.Attempts >= MaxAttempts
                ? Results.Json(new { message = "Забагато спроб, запросіть новий код." }, statusCode: 429)
                : Results.BadRequest(new { message = "Код недійсний, запросіть новий." });

        var correct = OwnCode.Matches(id, code, verification.CodeHash);

        if (!correct)
            return Results.BadRequest(new
            {
                message = "Неправильний код.",
                attemptsLeft = MaxAttempts - verification.Attempts
            });

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var used = await db.Verifications
            .Where(v => v.Id == id && v.VerifiedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.VerifiedAt, now), ct);

        if (used != 1)
            return Results.BadRequest(new { message = "Код недійсний, запросіть новий." });

        if (!string.IsNullOrEmpty(verification.Email))
        {
            var maskedPhone = MaskPhone(verification.Phone);
            var timeText = now.ToString("yyyy-MM-dd HH:mm:ss 'UTC'");
            var rawName = string.IsNullOrWhiteSpace(verification.Name) ? "Користувач" : verification.Name;
            var safeName = WebUtility.HtmlEncode(rawName);

            db.OutgoingMessages.Add(new OutgoingMessage
            {
                Channel = "email",
                Recipient = verification.Email,
                Subject = "Виконано вхід",
                Text = $"Вітаємо, {rawName}!\n\nВиконано вхід за номером {maskedPhone}.\nЧас: {timeText}",
                Html = $"""
                    <p>Вітаємо, <strong>{safeName}</strong>!</p>
                    <p>Виконано вхід за номером <code>{WebUtility.HtmlEncode(maskedPhone)}</code>.</p>
                    <p>Час: {WebUtility.HtmlEncode(timeText)}</p>
                    """
            });
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return Results.Ok(new { verification.Phone, verified = true });
    }

    private static async Task<IResult> GetAsync(Guid id, AppDbContext db, CancellationToken ct) =>
        await db.Verifications.FindAsync([id], ct) is { } v
            ? Results.Ok(new
            {
                v.Id,
                v.Channel,
                v.DeliveryStatus,
                v.Attempts,
                verified = v.VerifiedAt is not null
            })
            : Results.NotFound();

    private static async Task<IResult> RevokeAsync(
        Guid id, AppDbContext db, GatewayClient gateway, CancellationToken ct)
    {
        var verification = await db.Verifications.FindAsync([id], ct);
        if (verification is null)
            return Results.NotFound();

        if (verification.RequestId is not null)
            await gateway.RevokeAsync(verification.RequestId, ct);

        verification.ExpiresAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetMessagesAsync(AppDbContext db, CancellationToken ct)
    {
        var messages = await db.OutgoingMessages
            .OrderByDescending(m => m.Id)
            .Select(m => new
            {
                m.Id,
                m.Channel,
                m.Status,
                m.Attempts,
                m.LastError
            })
            .ToListAsync(ct);

        return Results.Ok(messages);
    }

    private static string MaskPhone(string phone) =>
        phone.Length >= 8 ? $"{phone[..6]}•••••{phone[^2..]}" : phone;
}