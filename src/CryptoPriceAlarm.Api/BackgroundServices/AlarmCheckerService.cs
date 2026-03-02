using System.Text;
using System.Text.Json;
using CryptoPriceAlarm.Api.Data;
using CryptoPriceAlarm.Api.Entities;
using CryptoPriceAlarm.Api.Messages;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace CryptoPriceAlarm.Api.BackgroundServices;

public class AlarmCheckerService : BackgroundService
{
    private const string PriceExchange = "price-updates";
    private const string PriceQueue = "price-updates-alarm-checker";
    private const string NotificationExchange = "alarm-notifications";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConnection _connection;
    private readonly ILogger<AlarmCheckerService> _logger;

    public AlarmCheckerService(
        IServiceScopeFactory scopeFactory,
        IConnection connection,
        ILogger<AlarmCheckerService> logger)
    {
        _scopeFactory = scopeFactory;
        _connection = connection;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("AlarmCheckerService started.");

        IChannel channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.ExchangeDeclareAsync(
            exchange: PriceExchange,
            type: ExchangeType.Fanout,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: PriceQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await channel.QueueBindAsync(
            queue: PriceQueue,
            exchange: PriceExchange,
            routingKey: string.Empty,
            arguments: null,
            cancellationToken: stoppingToken);

        AsyncEventingBasicConsumer consumer = new AsyncEventingBasicConsumer(channel);

        consumer.ReceivedAsync += async (sender, ea) =>
        {
            try
            {
                byte[] bodyArray = ea.Body.ToArray();
                PriceUpdateMessage? priceUpdate = JsonSerializer.Deserialize<PriceUpdateMessage>(
                    Encoding.UTF8.GetString(bodyArray));

                if (priceUpdate is null)
                {
                    await channel.BasicAckAsync(ea.DeliveryTag, false);
                    return;
                }

                _logger.LogDebug("Received price update: {Symbol} = {Price}", priceUpdate.Symbol, priceUpdate.Price);

                await CheckAlarmsForSymbol(priceUpdate);

                await channel.BasicAckAsync(ea.DeliveryTag, false);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error processing price update message.");
                await channel.BasicNackAsync(ea.DeliveryTag, false, true);
            }
        };

        await channel.BasicConsumeAsync(
            queue: PriceQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);

        await channel.CloseAsync(cancellationToken: CancellationToken.None);

        _logger.LogInformation("AlarmCheckerService stopped.");
    }

    private async Task CheckAlarmsForSymbol(PriceUpdateMessage priceUpdate)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        AlarmDbContext dbContext = scope.ServiceProvider.GetRequiredService<AlarmDbContext>();

        List<Alarm> activeAlarms = await dbContext.Alarms
            .Where(a => !a.IsTriggered && a.Symbol == priceUpdate.Symbol)
            .ToListAsync();

        foreach (Alarm alarm in activeAlarms)
        {
            bool shouldTrigger = alarm.AlarmType switch
            {
                AlarmType.Above => priceUpdate.Price >= alarm.TargetPrice,
                AlarmType.Below => priceUpdate.Price <= alarm.TargetPrice,
                _ => false
            };

            if (shouldTrigger)
            {
                alarm.IsTriggered = true;
                alarm.TriggeredPrice = priceUpdate.Price;
                alarm.TriggeredAt = DateTime.UtcNow;

                _logger.LogInformation(
                    "Alarm triggered: Id={AlarmId}, Symbol={Symbol}, Type={AlarmType}, TargetPrice={TargetPrice}, CurrentPrice={CurrentPrice}",
                    alarm.Id, alarm.Symbol, alarm.AlarmType, alarm.TargetPrice, priceUpdate.Price);

                List<NotificationChannel> channels = GetIndividualChannels(alarm.NotificationChannels);

                foreach (NotificationChannel notificationChannel in channels)
                {
                    Guid messageId = Guid.NewGuid();

                    AlarmNotificationMessage notification = new AlarmNotificationMessage
                    {
                        MessageId = messageId,
                        AlarmId = alarm.Id,
                        UserId = alarm.UserId,
                        Symbol = alarm.Symbol,
                        AlarmType = alarm.AlarmType,
                        Channel = notificationChannel,
                        TargetPrice = alarm.TargetPrice,
                        TriggeredPrice = priceUpdate.Price,
                        TriggeredAt = alarm.TriggeredAt.Value
                    };

                    OutboxMessage outboxMessage = new OutboxMessage
                    {
                        Exchange = NotificationExchange,
                        RoutingKey = string.Empty,
                        MessageBody = JsonSerializer.Serialize(notification),
                        CreatedAt = DateTime.UtcNow,
                        IsPublished = false
                    };

                    dbContext.OutboxMessages.Add(outboxMessage);

                    _logger.LogInformation(
                        "Outbox message created: AlarmId={AlarmId}, Channel={Channel}, MessageId={MessageId}",
                        alarm.Id, notificationChannel, messageId);
                }
            }
        }

        await dbContext.SaveChangesAsync();
    }

    private static List<NotificationChannel> GetIndividualChannels(NotificationChannel channels)
    {
        List<NotificationChannel> result = [];

        if (channels.HasFlag(NotificationChannel.Email))
        {
            result.Add(NotificationChannel.Email);
        }

        if (channels.HasFlag(NotificationChannel.Sms))
        {
            result.Add(NotificationChannel.Sms);
        }

        if (channels.HasFlag(NotificationChannel.Push))
        {
            result.Add(NotificationChannel.Push);
        }

        return result;
    }
}
