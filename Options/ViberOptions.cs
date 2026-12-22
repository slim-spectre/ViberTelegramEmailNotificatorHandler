using System.ComponentModel.DataAnnotations;

public class ViberOptions
{
    public const string SectionName = "Viber";

    [Required, Url]
    public string BaseUrl { get; set; } = string.Empty;

    [Required]
    public string Token { get; set; } = string.Empty;

    [Required]
    public string ViberSender { get; set; } = string.Empty;

    [Required]
    public string SmsSender { get; set; } = string.Empty;
}