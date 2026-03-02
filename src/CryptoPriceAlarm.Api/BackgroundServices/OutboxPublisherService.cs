using System.Text;
using CryptoPriceAlarm.Api.Data;
using CryptoPriceAlarm.Api.Entities;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;

namespace CryptoPriceAlarm.Api.BackgroundServices;

public class OutboxPublisherService : BackgroundService
{
    private const string NotificationExchange = "alarm-notifications";
    private const int BatchSize = 50;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConnection _connection;
    private readonly ILogger<OutboxPublisherService> _logger;

    public OutboxPublisherService(
        IServiceScopeFactory scopeFactory,
        IConnection connection,
        ILogger<OutboxPublisherService> logger)
    {
        _scopeFactory = scopeFactory;
        _connection = connection;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("OutboxPublisherService started.");

        IChannel channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.ExchangeDeclareAsync(
            exchange: NotificationExchange,
            type: ExchangeType.Fanout,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PublishPendingMessages(channel, stoppingToken);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error publishing outbox messages.");
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }

        await channel.CloseAsync(cancellationToken: CancellationToken.None);

        _logger.LogInformation("OutboxPublisherService stopped.");
    }

    private async Task PublishPendingMessages(IChannel channel, CancellationToken stoppingToken)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        AlarmDbContext dbContext = scope.ServiceProvider.GetRequiredService<AlarmDbContext>();

        List<OutboxMessage> messages = await dbContext.OutboxMessages
            .Where(m => !m.IsPublished)
            .OrderBy(m => m.CreatedAt)
            .Take(BatchSize)
            .ToListAsync(stoppingToken);

        if (messages.Count == 0)
            return;

        foreach (OutboxMessage message in messages)
        {
            byte[] body = Encoding.UTF8.GetBytes(message.MessageBody);

            await channel.BasicPublishAsync(
                exchange: message.Exchange,
                routingKey: message.RoutingKey,
                body: body,
                cancellationToken: stoppingToken);

            message.IsPublished = true;
            message.PublishedAt = DateTime.UtcNow;

            _logger.LogInformation(
                "Outbox message published: Id={OutboxMessageId}, Exchange={Exchange}",
                message.Id, message.Exchange);
        }

        await dbContext.SaveChangesAsync(stoppingToken);
    }
}
