using CryptoPriceAlarm.Api.Entities;

namespace CryptoPriceAlarm.Api.Messages;

public class AlarmNotificationMessage
{
    public Guid MessageId { get; set; }
    public long AlarmId { get; set; }
    public long UserId { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public AlarmType AlarmType { get; set; }
    public NotificationChannel Channel { get; set; }
    public decimal TargetPrice { get; set; }
    public decimal TriggeredPrice { get; set; }
    public DateTime TriggeredAt { get; set; }
}
