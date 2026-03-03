namespace CryptoPriceAlarm.Api.V1.Models.Responses;

public class QueryPricesResponse
{
    public string Symbol { get; set; } = string.Empty;
    public decimal CurrentPrice { get; set; }
}
