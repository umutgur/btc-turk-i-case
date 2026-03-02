namespace CryptoPriceAlarm.Api.Entities;

[Flags]
public enum NotificationChannel
{
    Email = 1,
    Sms = 2,
    Push = 4
}
