using CryptoPriceAlarm.Api.Entities;

namespace CryptoPriceAlarm.Api.Models.Requests;

public class PatchAlarmRequest
{
    public List<NotificationChannel> NotificationChannels { get; set; } = [];
}
