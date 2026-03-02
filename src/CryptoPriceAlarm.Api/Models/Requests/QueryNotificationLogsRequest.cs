namespace CryptoPriceAlarm.Api.Models.Requests;

public class QueryNotificationLogsRequest
{
    public long UserId { get; set; }
    public long? AlarmId { get; set; }
}
