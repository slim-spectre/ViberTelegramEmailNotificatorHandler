using System.Text.Json;
using CodeVerifier.Gateway;
using CodeVerifier.Models;
using CodeVerifier.Verification;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

public static class GatewayReports
{
    public static void MapGatewayReports(this WebApplication app)
    {
        app.MapPost("/webhooks/telegram-gateway", async (
            HttpRequest request, AppDbContext db,
            IOptions<GatewayOptions> options, CancellationToken ct) =>
        {
            using var buffer = new MemoryStream();
            await request.Body.CopyToAsync(buffer, ct);
            var body = buffer.ToArray();

            var timestamp = request.Headers["X-Request-Timestamp"].ToString();
            var signature = request.Headers["X-Request-Signature"].ToString();
            if (!GatewaySignature.IsValid(options.Value.Token, timestamp, body, signature))
                return Results.Unauthorized();

            if (!long.TryParse(timestamp, out var sentAt)
                || Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - sentAt) > 300)
                return Results.Unauthorized();

            var report = JsonSerializer.Deserialize<RequestStatus>(body, GatewayClient.Json)!;
            var verification = await db.Verifications
                .FirstOrDefaultAsync(v => v.RequestId == report.RequestId, ct);

            
            if (verification is null)
                return Results.StatusCode(503);

            var status = report.DeliveryStatus?.Status;

            
            if (Rank(status) > Rank(verification.DeliveryStatus))
                verification.DeliveryStatus = status;

            if (status == "expired" && verification.VerifiedAt is null && verification.Channel == Channel.Telegram)
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);

                var newCode = OwnCode.Create(options.Value.CodeLength);
                var newHash = OwnCode.Hash(verification.Id, newCode);
                var newExpiresAt = DateTime.UtcNow.AddSeconds(options.Value.TtlSeconds);

                var updated = await db.Verifications
                    .Where(v => v.Id == verification.Id
                                && v.Channel == Channel.Telegram
                                && v.VerifiedAt == null)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(v => v.Channel, Channel.Viber)
                        .SetProperty(v => v.CodeHash, newHash)
                        .SetProperty(v => v.ExpiresAt, newExpiresAt)
                        .SetProperty(v => v.DeliveryStatus, status), ct);

                if (updated == 1)
                {
                    db.OutgoingMessages.Add(new OutgoingMessage
                    {
                        Channel = "viber",
                        Recipient = verification.Phone,
                        Text = $"Код підтвердження: {newCode}"
                    });
                    await db.SaveChangesAsync(ct);
                }

                await tx.CommitAsync(ct);
                return Results.Ok();
            }

            await db.SaveChangesAsync(ct);
            return Results.Ok();
        });
    }

    private static int Rank(string? status) => status switch
    {
        "sent" => 1,
        "delivered" => 2,
        "read" => 3,
        "expired" or "revoked" => 4,
        _ => 0
    };
}