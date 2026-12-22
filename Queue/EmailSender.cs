using CodeVerifier.Models;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace CodeVerifier.Queue;

public class EmailSender(IOptions<EmailOptions> options) : IMessageSender
{
    public async Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        var opts = options.Value;

        var email = new MimeMessage();
        email.From.Add(new MailboxAddress(opts.FromName, opts.FromAddress));
        email.To.Add(MailboxAddress.Parse(message.Recipient));
        email.Subject = message.Subject ?? "Сповіщення";

        var builder = new BodyBuilder
        {
            TextBody = message.Text,
            HtmlBody = message.Html
        };
        email.Body = builder.ToMessageBody();

        var security = Enum.TryParse<SecureSocketOptions>(opts.Security, ignoreCase: true, out var parsed)
            ? parsed
            : SecureSocketOptions.None;

        using var client = new SmtpClient();
        try
        {
            await client.ConnectAsync(opts.Host, opts.Port, security, cancellationToken);
            await client.SendAsync(email, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);
        }
        catch (SmtpCommandException ex)
        {
            var isPermanent = (int)ex.StatusCode >= 500;
            throw new SendException($"SMTP {(int)ex.StatusCode}: {ex.Message}", isPermanent);
        }
    }
}