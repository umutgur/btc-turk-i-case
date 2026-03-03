namespace CryptoPriceAlarm.Api.V1.Models.Requests;

public class QueryAlarmsRequest
{
    public long UserId { get; set; }
    public bool? IsTriggered { get; set; }
    public string? Symbol { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}
