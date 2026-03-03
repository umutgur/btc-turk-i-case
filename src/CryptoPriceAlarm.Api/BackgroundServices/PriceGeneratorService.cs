using CryptoPriceAlarm.Api.Messages;
using MassTransit;

namespace CryptoPriceAlarm.Api.BackgroundServices;

public class PriceGeneratorService : BackgroundService
{
    private static readonly Dictionary<string, decimal> BasePrices = new()
    {
        { "BTC", 95000m },
        { "ETH", 3200m },
        { "SOL", 180m }
    };

    private readonly PriceStore _priceStore;
    private readonly IBus _bus;
    private readonly ILogger<PriceGeneratorService> _logger;
    private readonly Random _random = new();

    public PriceGeneratorService(PriceStore priceStore, IBus bus, ILogger<PriceGeneratorService> logger)
    {
        _priceStore = priceStore;
        _bus = bus;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("PriceGeneratorService started.");

        foreach (KeyValuePair<string, decimal> basePrice in BasePrices)
        {
            _priceStore.UpdatePrice(basePrice.Key, basePrice.Value);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            foreach (KeyValuePair<string, decimal> basePrice in BasePrices)
            {
                double changePercent = (_random.NextDouble() - 0.5) * 0.04;
                decimal currentPrice = _priceStore.GetPrice(basePrice.Key);
                decimal newPrice = currentPrice * (1 + (decimal)changePercent);
                newPrice = Math.Round(newPrice, 2);

                _priceStore.UpdatePrice(basePrice.Key, newPrice);

                await _bus.Publish(new PriceUpdated
                {
                    Symbol = basePrice.Key,
                    Price = newPrice,
                    Timestamp = DateTime.UtcNow
                }, stoppingToken);

                _logger.LogDebug("Price updated and published: {Symbol} = {Price}", basePrice.Key, newPrice);
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }

        _logger.LogInformation("PriceGeneratorService stopped.");
    }
}
