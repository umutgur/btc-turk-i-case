using CryptoPriceAlarm.Api.Entities;

namespace CryptoPriceAlarm.Api.V1.Models.Responses;

public class QueryAlarmsResponse
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public decimal TargetPrice { get; set; }
    public AlarmType AlarmType { get; set; }
    public List<string> NotificationChannels { get; set; } = [];
    public bool IsTriggered { get; set; }
    public decimal? TriggeredPrice { get; set; }
    public DateTime? TriggeredAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
