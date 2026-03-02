using System.Globalization;
using StackExchange.Redis;

namespace CryptoPriceAlarm.Api.BackgroundServices;

public class PriceStore
{
    private const string HashKey = "crypto:prices";
    private readonly IDatabase _db;

    public PriceStore(IConnectionMultiplexer multiplexer)
    {
        _db = multiplexer.GetDatabase();
    }

    public void UpdatePrice(string symbol, decimal price)
    {
        _db.HashSet(HashKey, symbol, price.ToString(CultureInfo.InvariantCulture));
    }

    public decimal GetPrice(string symbol)
    {
        RedisValue value = _db.HashGet(HashKey, symbol);
        return value.HasValue ? decimal.Parse((string)value!, CultureInfo.InvariantCulture) : 0;
    }

    public Dictionary<string, decimal> GetAllPrices()
    {
        HashEntry[] entries = _db.HashGetAll(HashKey);
        Dictionary<string, decimal> prices = new(entries.Length);
        foreach (HashEntry entry in entries)
        {
            prices[entry.Name!] = decimal.Parse((string)entry.Value!, CultureInfo.InvariantCulture);
        }
        return prices;
    }
}
