namespace CryptoPriceAlarm.Api.Entities;

public class OutboxMessage
{
    public long Id { get; set; }
    public string MessageBody { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? PublishedAt { get; set; }
    public bool IsPublished { get; set; }
}
