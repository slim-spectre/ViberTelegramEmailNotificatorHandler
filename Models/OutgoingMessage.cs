public enum MessageStatus { Pending, Sent, Failed }

public class OutgoingMessage
{
    public int Id { get; set; }
    public required string Channel { get; set; }   
    public required string Recipient { get; set; } 
    public string? Subject { get; set; }
    public required string Text { get; set; }
    public string? Html { get; set; }
    public MessageStatus Status { get; set; } = MessageStatus.Pending;
    public int Attempts { get; set; }
    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;
    public string RequestId { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime? SentAt { get; set; }
    public string? LastError { get; set; }
}