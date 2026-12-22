using System.ComponentModel.DataAnnotations;

public class QueueOptions
{
    public const string SectionName = "Queue";

    [Required, MinLength(1)]
    public int[] RetryDelaysSeconds { get; set; } = [];
}