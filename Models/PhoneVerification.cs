public enum Channel { Telegram, Viber }

public class PhoneVerification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Phone { get; set; }
    public string? Email { get; set; }
    public string? Name { get; set; }
    public Channel Channel { get; set; }
    public string? RequestId { get; set; }          // ідентифікатор запиту в Gateway
    public string CodeHash { get; set; } = "";      // сам код не зберігаємо
    public string? DeliveryStatus { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? VerifiedAt { get; set; }
}