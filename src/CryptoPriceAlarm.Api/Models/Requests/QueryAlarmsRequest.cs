namespace CryptoPriceAlarm.Api.Models.Requests;

public class QueryAlarmsRequest
{
    public long UserId { get; set; }
    public bool? IsTriggered { get; set; }
    public string? Symbol { get; set; }
}
