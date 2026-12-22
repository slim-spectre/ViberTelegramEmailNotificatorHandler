using System.Net.Http.Json;
using System.Text.Json;
using CodeVerifier.Models;
using Microsoft.Extensions.Options;

namespace CodeVerifier.Queue;

public class ViberSender(HttpClient httpClient, IOptions<ViberOptions> options) : IMessageSender
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public async Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var recipient = message.Recipient.TrimStart('+');

        var payload = new
        {
            recipients = new[] { recipient },
            viber = new
            {
                sender = opts.ViberSender,
                text = message.Text,
                ttl = 300
            },
            sms = new
            {
                sender = opts.SmsSender,
                text = message.Text
            },
            sequence_id = message.RequestId
        };

        using var response = await httpClient.PostAsJsonAsync(
            "message/send.json", payload, JsonOptions, cancellationToken);

        var result = await response.Content.ReadFromJsonAsync<TurboResponse>(JsonOptions, cancellationToken)
            ?? throw new SendException("Порожня відповідь від TurboSMS", isPermanent: false);

        var item = result.ResponseResult?.FirstOrDefault();

        if (!string.IsNullOrEmpty(item?.MessageId))
            return;

        var code = item?.ResponseCode ?? result.ResponseCode;
        var status = item?.ResponseStatus ?? result.ResponseStatus;

        var isPermanent = code is not (300 or 404 or 406 or 500 or 503);
        throw new SendException($"TurboSMS {code}: {status}", isPermanent);
    }

    private record TurboResponse(int ResponseCode, string ResponseStatus, TurboRecipient[]? ResponseResult);
    private record TurboRecipient(int ResponseCode, string ResponseStatus, string? MessageId);
}