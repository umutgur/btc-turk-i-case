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

    // Hosted service olarak çalışacak bu method, uygulama başladığında çalışmaya başlayacak ve durduruluncaya kadar devam edecek
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("PriceGeneratorService started.");

        // Başlangıçta her kripto para için temel fiyatları PriceStore'a ekleyelim
        foreach (KeyValuePair<string, decimal> basePrice in BasePrices)
        {
            _priceStore.UpdatePrice(basePrice.Key, basePrice.Value);
        }

        // Döngü içinde her 5 saniyede bir fiyatları güncelleyelim ve PriceUpdated mesajını yayınlayalım
        while (!stoppingToken.IsCancellationRequested)
        {
            foreach (KeyValuePair<string, decimal> basePrice in BasePrices)
            {
                // Fiyat değişimini rastgele olarak -2% ile +2% arasında simüle edelim
                // _random.NextDouble() 0 ile 1 arasında bir değer döndürür, bu değeri -0.5 ile çarparak 
                // -0.5 ile +0.5 arasında bir değer elde ederiz, 
                // ardından bunu 0.04 ile çarparak -0.02 ile +0.02 arasında bir değişim yüzdesi elde ederiz
                double changePercent = (_random.NextDouble() - 0.5) * 0.04;
                decimal currentPrice = _priceStore.GetPrice(basePrice.Key);
                decimal newPrice = currentPrice * (1 + (decimal)changePercent);
                newPrice = Math.Round(newPrice, 2);

                _priceStore.UpdatePrice(basePrice.Key, newPrice);

                // PriceUpdated mesajını yayınlayalım
                // Publish methodu, mesajı ilgili tüketicilere göndermek için MassTransit tarafından sağlanır.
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
