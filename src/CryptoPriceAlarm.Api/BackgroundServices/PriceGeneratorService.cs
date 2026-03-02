using System.Text;
using System.Text.Json;
using CryptoPriceAlarm.Api.Messages;
using RabbitMQ.Client;

namespace CryptoPriceAlarm.Api.BackgroundServices;

public class PriceGeneratorService : BackgroundService
{
    private const string ExchangeName = "price-updates";

    private static readonly Dictionary<string, decimal> BasePrices = new()
    {
        { "BTC", 95000m },
        { "ETH", 3200m },
        { "SOL", 180m }
    };

    private readonly PriceStore _priceStore;
    private readonly IConnection _connection;
    private readonly ILogger<PriceGeneratorService> _logger;
    private readonly Random _random = new();

    public PriceGeneratorService(PriceStore priceStore, IConnection connection, ILogger<PriceGeneratorService> logger)
    {
        _priceStore = priceStore;
        _connection = connection;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("PriceGeneratorService started.");

        IChannel channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await channel.ExchangeDeclareAsync(
            exchange: ExchangeName,
            type: ExchangeType.Fanout,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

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

                PriceUpdateMessage message = new PriceUpdateMessage
                {
                    Symbol = basePrice.Key,
                    Price = newPrice,
                    Timestamp = DateTime.UtcNow
                };

                byte[] body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
                await channel.BasicPublishAsync(
                    exchange: ExchangeName,
                    routingKey: string.Empty,
                    body: body,
                    cancellationToken: stoppingToken);

                _logger.LogDebug("Price updated and published: {Symbol} = {Price}", basePrice.Key, newPrice);
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }

        await channel.CloseAsync(cancellationToken: stoppingToken);

        _logger.LogInformation("PriceGeneratorService stopped.");
    }
}
