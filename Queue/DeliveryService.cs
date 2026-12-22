using CodeVerifier.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CodeVerifier.Queue;

public class DeliveryService(
    IServiceScopeFactory scopeFactory,
    IOptions<QueueOptions> queueOptions,
    ILogger<DeliveryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await DeliverDueAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Обробка черги не вдалася");
            }
        }
    }

    private async Task DeliverDueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var delays = queueOptions.Value.RetryDelaysSeconds;
        var now = DateTime.UtcNow;

        var due = await db.OutgoingMessages
            .Where(m => m.Status == MessageStatus.Pending && m.NextAttemptAt <= now)
            .OrderBy(m => m.NextAttemptAt)
            .Take(20)
            .ToListAsync(cancellationToken);

        foreach (var message in due)
        {
            var sender = scope.ServiceProvider.GetRequiredKeyedService<IMessageSender>(message.Channel);
            message.Attempts++;

            try
            {
                await sender.SendAsync(message, cancellationToken);
                message.Status = MessageStatus.Sent;
                message.SentAt = DateTime.UtcNow;
                message.LastError = null;

                if (message.Channel == "viber")
                    message.Text = string.Empty;
            }
            catch (SendException ex)
            {
                message.LastError = ex.Message;

                if (ex.IsPermanent || message.Attempts > delays.Length)
                {
                    message.Status = MessageStatus.Failed;
                    if (message.Channel == "viber")
                        message.Text = string.Empty;
                }
                else
                {
                    message.NextAttemptAt = DateTime.UtcNow.AddSeconds(delays[message.Attempts - 1]);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.LastError = ex.Message;

                if (message.Attempts > delays.Length)
                {
                    message.Status = MessageStatus.Failed;
                    if (message.Channel == "viber")
                        message.Text = string.Empty;
                }
                else
                {
                    message.NextAttemptAt = DateTime.UtcNow.AddSeconds(delays[message.Attempts - 1]);
                }
            }

            await db.SaveChangesAsync(cancellationToken);
        }
    }
}