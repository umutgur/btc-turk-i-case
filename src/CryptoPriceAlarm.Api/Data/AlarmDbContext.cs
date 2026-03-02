using CryptoPriceAlarm.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace CryptoPriceAlarm.Api.Data;

public class AlarmDbContext : DbContext
{
    public AlarmDbContext(DbContextOptions<AlarmDbContext> options) : base(options)
    {
    }

    public DbSet<Alarm> Alarms => Set<Alarm>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Alarm>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(10);
            entity.Property(e => e.TargetPrice).HasPrecision(18, 8);
            entity.Property(e => e.TriggeredPrice).HasPrecision(18, 8);
            entity.HasMany(e => e.NotificationLogs)
                  .WithOne(e => e.Alarm)
                  .HasForeignKey(e => e.AlarmId);
        });

        modelBuilder.Entity<NotificationLog>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(10);
            entity.Property(e => e.TargetPrice).HasPrecision(18, 8);
            entity.Property(e => e.TriggeredPrice).HasPrecision(18, 8);
        });

        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Exchange).IsRequired().HasMaxLength(256);
            entity.Property(e => e.RoutingKey).IsRequired().HasMaxLength(256);
            entity.Property(e => e.MessageBody).IsRequired();
            entity.HasIndex(e => new { e.IsPublished, e.CreatedAt })
                  .HasFilter("[IsPublished] = 0");
        });

        modelBuilder.Entity<InboxMessage>(entity =>
        {
            entity.HasKey(e => e.MessageId);
        });
    }
}
