using CryptoPriceAlarm.Api.Entities;

namespace CryptoPriceAlarm.Api.V1.Models.Requests;

public class CreateAlarmRequest
{
    public long UserId { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public decimal TargetPrice { get; set; }
    public AlarmType AlarmType { get; set; }
    public List<NotificationChannel> NotificationChannels { get; set; } = [];
}
