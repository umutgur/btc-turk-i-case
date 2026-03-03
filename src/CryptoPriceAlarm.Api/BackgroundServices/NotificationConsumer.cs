using CryptoPriceAlarm.Api.Data;
using CryptoPriceAlarm.Api.Entities;
using CryptoPriceAlarm.Api.Messages;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace CryptoPriceAlarm.Api.BackgroundServices;

public class NotificationConsumer : IConsumer<AlarmTriggered>
{
    private readonly AlarmDbContext _dbContext;
    private readonly ILogger<NotificationConsumer> _logger;

    public NotificationConsumer(AlarmDbContext dbContext, ILogger<NotificationConsumer> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task Consume(ConsumeContext<AlarmTriggered> context)
    {
        AlarmTriggered notification = context.Message;

        InboxMessage? existing = await _dbContext.InboxMessages.FindAsync(notification.MessageId);
        if (existing is not null)
        {
            _logger.LogInformation(
                "Duplicate message skipped: MessageId={MessageId}, AlarmId={AlarmId}",
                notification.MessageId, notification.AlarmId);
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

        _dbContext.NotificationLogs.Add(log);
        _dbContext.InboxMessages.Add(inboxMessage);

        try
        {
            await _dbContext.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            _logger.LogWarning(
                "Inbox constraint violation (race condition): MessageId={MessageId}",
                notification.MessageId);
            return;
        }

        _logger.LogInformation(
            "Notification log saved: AlarmId={AlarmId}, Channel={Channel}, Success={IsSuccess}",
            notification.AlarmId, notification.Channel, isSuccess);
    }

    private bool SendMockNotification(AlarmTriggered notification)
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
