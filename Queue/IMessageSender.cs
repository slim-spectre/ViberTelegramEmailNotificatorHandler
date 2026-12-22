using CodeVerifier.Models;

namespace CodeVerifier.Queue;

public interface IMessageSender
{
    Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken);
}

// Сервіс відповів відмовою. Мережеві збої сюди не входять
public class SendException(string error, bool isPermanent) : Exception(error)
{
    public bool IsPermanent { get; } = isPermanent;
}