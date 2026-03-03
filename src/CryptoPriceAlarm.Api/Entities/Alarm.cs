namespace CryptoPriceAlarm.Api.Entities;

public class Alarm
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public decimal TargetPrice { get; set; }
    public AlarmType AlarmType { get; set; }
    public NotificationChannel NotificationChannels { get; set; }
    public bool IsTriggered { get; set; }
    public decimal? TriggeredPrice { get; set; }
    public DateTime? TriggeredAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = null!;

    public List<NotificationLog> NotificationLogs { get; set; } = [];
}
