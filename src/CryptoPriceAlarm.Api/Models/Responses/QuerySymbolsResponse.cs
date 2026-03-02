namespace CryptoPriceAlarm.Api.Models.Responses;

public class QuerySymbolsResponse
{
    public string Symbol { get; set; } = string.Empty;
    public decimal CurrentPrice { get; set; }
}
