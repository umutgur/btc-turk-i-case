using System.Text.Json;
using CryptoPriceAlarm.Api.Data;
using CryptoPriceAlarm.Api.Entities;
using CryptoPriceAlarm.Api.Messages;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace CryptoPriceAlarm.Api.BackgroundServices;

/// <summary>
/// PriceUpdated mesajlarını tüketen bu consumer, ilgili alarmları kontrol eder ve tetiklenmesi gereken alarmlar varsa bunları tetikler.
/// Tetiklenen alarmlar için OutboxMessages tablosuna yeni kayıtlar ekler, böylece OutboxPublisherService bu mesajları yayınlayabilir.
/// </summary>
public class AlarmCheckerConsumer : IConsumer<PriceUpdated>
{
    private readonly AlarmDbContext _dbContext;
    private readonly ILogger<AlarmCheckerConsumer> _logger;

    public AlarmCheckerConsumer(AlarmDbContext dbContext, ILogger<AlarmCheckerConsumer> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task Consume(ConsumeContext<PriceUpdated> context)
    {
        PriceUpdated priceUpdate = context.Message;

        _logger.LogDebug("Received price update: {Symbol} = {Price}", priceUpdate.Symbol, priceUpdate.Price);

        // IMPROVEMENT: Bu iyi bir sorgu değil, tüm aktif alarmlar gerekli gereksiz çekilmiş.
        // Daha iyisi above ve below alarmlarını ayrı ayrı;
        //  Above için: oldPrice < targetPrice <= newprice 
        //  Below için: newPrice <= targetPrice < oldPrice
        // şeklinde sorgulamak olurdu, böylece sadece tetiklenme ihtimali olan alarmlar çekilmiş olurdu.
        List<Alarm> activeAlarms = await _dbContext.Alarms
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

            if (!shouldTrigger)
            {
                continue;
            }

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

                AlarmTriggered notification = new AlarmTriggered
                {
                    MessageId = messageId,
                    AlarmId = alarm.Id,
                    UserId = alarm.UserId,
                    Symbol = alarm.Symbol,
                    AlarmType = alarm.AlarmType,
                    Channel = notificationChannel,
                    TargetPrice = alarm.TargetPrice,
                    TriggeredPrice = priceUpdate.Price,
                    TriggeredAt = alarm.TriggeredAt!.Value
                };

                OutboxMessage outboxMessage = new OutboxMessage
                {
                    MessageBody = JsonSerializer.Serialize(notification),
                    CreatedAt = DateTime.UtcNow,
                    IsPublished = false
                };

                _dbContext.OutboxMessages.Add(outboxMessage);

                _logger.LogInformation(
                    "Outbox message created: AlarmId={AlarmId}, Channel={Channel}, MessageId={MessageId}",
                    alarm.Id, notificationChannel, messageId);
            }

            try
            {
                // Ala
                await _dbContext.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                _logger.LogWarning(
                    "Concurrency conflict for AlarmId={AlarmId}. Another instance already handled it.",
                    alarm.Id);

                foreach (Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry in _dbContext.ChangeTracker.Entries())
                {
                    entry.State = EntityState.Detached;
                }
            }
        }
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
