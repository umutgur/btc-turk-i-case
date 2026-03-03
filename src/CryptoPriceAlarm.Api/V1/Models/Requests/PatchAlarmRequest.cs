using CryptoPriceAlarm.Api.Entities;

namespace CryptoPriceAlarm.Api.V1.Models.Requests;

public class PatchAlarmRequest
{
    public List<NotificationChannel> NotificationChannels { get; set; } = [];
}
