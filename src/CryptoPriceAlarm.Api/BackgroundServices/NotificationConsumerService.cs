using System.Text;
using System.Text.Json;
using CryptoPriceAlarm.Api.Data;
using CryptoPriceAlarm.Api.Entities;
using CryptoPriceAlarm.Api.Messages;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace CryptoPriceAlarm.Api.BackgroundServices;

public class NotificationConsumerService : BackgroundService
{
    private const string NotificationExchange = "alarm-notifications";
    private const string NotificationQueue = "alarm-notifications-processor";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConnection _connection;
    private readonly ILogger<NotificationConsumerService> _logger;

    public NotificationConsumerService(
        IServiceScopeFactory scopeFactory,
        IConnection connection,
        ILogger<NotificationConsumerService> logger)
    {
        _scopeFactory = scopeFactory;
        _connection = connection;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("NotificationConsumerService started.");

        IChannel channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.ExchangeDeclareAsync(
            exchange: NotificationExchange,
            type: ExchangeType.Fanout,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: NotificationQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await channel.QueueBindAsync(
            queue: NotificationQueue,
            exchange: NotificationExchange,
            routingKey: string.Empty,
            arguments: null,
            cancellationToken: stoppingToken);

        AsyncEventingBasicConsumer consumer = new AsyncEventingBasicConsumer(channel);

        consumer.ReceivedAsync += async (sender, ea) =>
        {
            try
            {
                byte[] bodyArray = ea.Body.ToArray();
                AlarmNotificationMessage? notification = JsonSerializer.Deserialize<AlarmNotificationMessage>(
                    Encoding.UTF8.GetString(bodyArray));

                if (notification is null)
                {
                    await channel.BasicAckAsync(ea.DeliveryTag, false);
                    return;
                }

                using IServiceScope scope = _scopeFactory.CreateScope();
                AlarmDbContext dbContext = scope.ServiceProvider.GetRequiredService<AlarmDbContext>();

                InboxMessage? existing = await dbContext.InboxMessages.FindAsync(notification.MessageId);
                if (existing is not null)
                {
                    _logger.LogInformation(
                        "Duplicate message skipped: MessageId={MessageId}, AlarmId={AlarmId}",
                        notification.MessageId, notification.AlarmId);
                    await channel.BasicAckAsync(ea.DeliveryTag, false);
                    return;
                }

                _logger.LogInformation(
                    "Processing notification: AlarmId={AlarmId}, Channel={Channel}, Symbol={Symbol}",
                    notification.AlarmId, notification.Channel, notification.Symbol);

                bool isSuccess = SendMockNotification(notification);

                NotificationLog log = new NotificationLog
                {
                    AlarmId = notification.AlarmId,
                    UserId = notification.UserId,
                    Symbol = notification.Symbol,
                    AlarmType = notification.AlarmType,
                    Channel = notification.Channel,
                    TargetPrice = notification.TargetPrice,
                    TriggeredPrice = notification.TriggeredPrice,
                    TriggeredAt = notification.TriggeredAt,
                    SentAt = DateTime.UtcNow,
                    IsSuccess = isSuccess
                };

                InboxMessage inboxMessage = new InboxMessage
                {
                    MessageId = notification.MessageId,
                    ProcessedAt = DateTime.UtcNow
                };

                dbContext.NotificationLogs.Add(log);
                dbContext.InboxMessages.Add(inboxMessage);

                try
                {
                    await dbContext.SaveChangesAsync();
                }
                catch (DbUpdateException)
                {
                    _logger.LogWarning(
                        "Inbox constraint violation (race condition): MessageId={MessageId}",
                        notification.MessageId);
                    await channel.BasicAckAsync(ea.DeliveryTag, false);
                    return;
                }

                _logger.LogInformation(
                    "Notification log saved: AlarmId={AlarmId}, Channel={Channel}, Success={IsSuccess}",
                    notification.AlarmId, notification.Channel, isSuccess);

                await channel.BasicAckAsync(ea.DeliveryTag, false);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error processing notification message.");
                await channel.BasicNackAsync(ea.DeliveryTag, false, true);
            }
        };

        await channel.BasicConsumeAsync(
            queue: NotificationQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);

        await channel.CloseAsync(cancellationToken: CancellationToken.None);

        _logger.LogInformation("NotificationConsumerService stopped.");
    }

    private bool SendMockNotification(AlarmNotificationMessage notification)
    {
        string notificationUrl = notification.Channel switch
        {
            NotificationChannel.Email => "https://mock-notification.example.com/email",
            NotificationChannel.Sms => "https://mock-notification.example.com/sms",
            NotificationChannel.Push => "https://mock-notification.example.com/push",
            _ => "https://mock-notification.example.com/unknown"
        };

        _logger.LogInformation(
            "Mock HTTP notification: POST {Url} - UserId={UserId}, Symbol={Symbol}, Channel={Channel}, TargetPrice={TargetPrice}, TriggeredPrice={TriggeredPrice}",
            notificationUrl, notification.UserId, notification.Symbol, notification.Channel,
            notification.TargetPrice, notification.TriggeredPrice);

        return true;
    }
}
