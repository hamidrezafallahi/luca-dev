namespace Domain.Entities;

public sealed class IndexNowSubmission
{
    public long Id { get; set; }
    public Guid BatchId { get; set; }
    public string Url { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public string Status { get; set; } = "Pending";
    public int? HttpStatusCode { get; set; }
    public string? ErrorMessage { get; set; }
}
