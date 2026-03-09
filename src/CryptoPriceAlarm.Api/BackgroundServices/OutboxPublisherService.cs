using System.Text.Json;
using CryptoPriceAlarm.Api.Data;
using CryptoPriceAlarm.Api.Entities;
using CryptoPriceAlarm.Api.Messages;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace CryptoPriceAlarm.Api.BackgroundServices;

// Outbox pattern'ini uygulayan bu background service, veritabanındaki 
// OutboxMessages tablosunu düzenli olarak kontrol eder ve yayınlanmamış mesajları 
// MassTransit aracılığıyla yayınlar.
public class OutboxPublisherService : BackgroundService
{
    private const string LockKey = "outbox-publisher-lock";
    private static readonly TimeSpan LockTtl = TimeSpan.FromSeconds(30);
    private const int BatchSize = 50;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IBus _bus;
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<OutboxPublisherService> _logger;
    private readonly string _lockValue = Guid.NewGuid().ToString();

    public OutboxPublisherService(
        IServiceScopeFactory scopeFactory,
        IBus bus,
        IConnectionMultiplexer redis,
        ILogger<OutboxPublisherService> logger)
    {
        _scopeFactory = scopeFactory;
        _bus = bus;
        _redis = redis;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("OutboxPublisherService started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                IDatabase db = _redis.GetDatabase();

                // Eğer uygulama dağıtık şekilde çalışıyorsa, birden fazla instance'ın aynı anda mesajları yayınlamasını önlemek için Redis tabanlı bir kilit mekanizması kullanıyoruz.
                // StringSetAsync methodu, belirtilen anahtara bir değer atar ve When.NotExists parametresi ile sadece anahtar mevcut değilse başarılı olur.
                // 
                // ====== NOT ====== 
                // Bu basit kilit mekanizması, uygulamanın ölçeklenebilirliğini sınırlayabilir, çünkü sadece bir instance aynı anda mesajları yayınlayabilir. 
                // Ancak, Outbox pattern'inde genellikle bu tür bir seri işleme yeterlidir ve karmaşık dağıtık kilit mekanizmalarına ihtiyaç duyulmaz.
                // Bunun yerine uygulamanın yatay olarak ölçeklenmesine daha uygun bir mimari olan row claim yapısı da kullanılabilirdi.
                bool lockAcquired = await db.StringSetAsync(LockKey, _lockValue, LockTtl, When.NotExists);

                if (!lockAcquired)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                    continue;
                }

                try
                {
                    await PublishPendingMessages(stoppingToken);
                }
                finally
                {
                    // Kilidi serbest bırakmak için, Lua script'i kullanarak sadece bizim kilidimiz varsa silme işlemi yapıyoruz.
                    // Bu, diğer instance'ların kilidi yanlışlıkla serbest bırakmasını önler.
                    // LUA script'i kullanma amacımız şöyledir: 
                    // Redis'te atomik bir şekilde "Eğer bu anahtarın değeri benim belirlediğim değere eşitse, o zaman bu anahtarı sil" 
                    // işlemi yapmaktır.
                    const string luaScript = """
                        if redis.call('get', KEYS[1]) == ARGV[1] then
                            return redis.call('del', KEYS[1])
                        else
                            return 0
                        end
                        """;

                    await db.ScriptEvaluateAsync(luaScript, [(RedisKey)LockKey], [(RedisValue)_lockValue]);
                }
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error publishing outbox messages.");
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }

        _logger.LogInformation("OutboxPublisherService stopped.");
    }

    // Bu method, veritabanındaki OutboxMessages tablosunu kontrol eder, yayınlanmamış mesajları alır, MassTransit aracılığıyla yayınlar ve ardından mesajların durumunu günceller.
    private async Task PublishPendingMessages(CancellationToken stoppingToken)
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


        // Her bir mesaj için, mesaj gövdesini AlarmTriggered nesnesine deserialize ediyoruz ve MassTransit aracılığıyla yayınlıyoruz.
        foreach (OutboxMessage message in messages)
        {
            AlarmTriggered? alarmTriggered = JsonSerializer.Deserialize<AlarmTriggered>(message.MessageBody);

            if (alarmTriggered is not null)
            {
                await _bus.Publish(alarmTriggered, stoppingToken);
            }

            message.IsPublished = true;
            message.PublishedAt = DateTime.UtcNow;

            _logger.LogInformation(
                "Outbox message published: Id={OutboxMessageId}",
                message.Id);
        }

        await dbContext.SaveChangesAsync(stoppingToken);
    }
}
