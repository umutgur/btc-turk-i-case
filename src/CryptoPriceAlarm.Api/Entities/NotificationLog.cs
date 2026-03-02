namespace CryptoPriceAlarm.Api.Entities;

public class NotificationLog
{
    public long Id { get; set; }
    public long AlarmId { get; set; }
    public long UserId { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public AlarmType AlarmType { get; set; }
    public NotificationChannel Channel { get; set; }
    public decimal TargetPrice { get; set; }
    public decimal TriggeredPrice { get; set; }
    public DateTime TriggeredAt { get; set; }
    public DateTime SentAt { get; set; }
    public bool IsSuccess { get; set; }

    public Alarm Alarm { get; set; } = null!;
}
