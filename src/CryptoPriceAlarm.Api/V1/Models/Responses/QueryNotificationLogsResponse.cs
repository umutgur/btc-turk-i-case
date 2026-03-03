using CryptoPriceAlarm.Api.Entities;

namespace CryptoPriceAlarm.Api.V1.Models.Responses;

public class QueryNotificationLogsResponse
{
    public long Id { get; set; }
    public long AlarmId { get; set; }
    public long UserId { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public AlarmType AlarmType { get; set; }
    public string Channel { get; set; } = string.Empty;
    public decimal TargetPrice { get; set; }
    public decimal TriggeredPrice { get; set; }
    public DateTime TriggeredAt { get; set; }
    public DateTime SentAt { get; set; }
    public bool IsSuccess { get; set; }
}
