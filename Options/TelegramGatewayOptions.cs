using System.ComponentModel.DataAnnotations;

public class TelegramGatewayOptions
{
    public const string SectionName = "TelegramGateway";

    [Required, Url]
    public string BaseUrl { get; set; } = string.Empty;

    [Required]
    public string Token { get; set; } = string.Empty;

    [Range(4, 8)]
    public int CodeLength { get; set; } = 6;

    [Range(30, 3600)]
    public int TtlSeconds { get; set; } = 300;

    [Required, Url]
    public string PublicUrl { get; set; } = string.Empty;
}