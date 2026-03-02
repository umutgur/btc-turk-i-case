namespace CryptoPriceAlarm.Api.Messages;

public class PriceUpdateMessage
{
    public string Symbol { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public DateTime Timestamp { get; set; }
}
