namespace CryptoPriceAlarm.Api.V1.Models.Requests;

public class QueryNotificationLogsRequest
{
    public long UserId { get; set; }
    public long? AlarmId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}
