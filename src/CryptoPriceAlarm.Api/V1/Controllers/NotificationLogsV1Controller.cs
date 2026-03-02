using Asp.Versioning;
using CryptoPriceAlarm.Api.Data;
using CryptoPriceAlarm.Api.Entities;
using CryptoPriceAlarm.Api.Models.Requests;
using CryptoPriceAlarm.Api.Models.Responses;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CryptoPriceAlarm.Api.V1.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/notification-logs")]
[ApiExplorerSettings(GroupName = "v1")]
public class NotificationLogsV1Controller : ControllerBase
{
    private readonly AlarmDbContext _dbContext;

    public NotificationLogsV1Controller(AlarmDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    [HttpGet("")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<QueryNotificationLogsResponse>))]
    public async Task<IActionResult> QueryNotificationLogs([FromQuery] QueryNotificationLogsRequest request)
    {
        IQueryable<NotificationLog> query = _dbContext.NotificationLogs
            .Where(n => n.UserId == request.UserId);

        if (request.AlarmId.HasValue)
        {
            query = query.Where(n => n.AlarmId == request.AlarmId.Value);
        }

        List<NotificationLog> logs = await query.OrderByDescending(n => n.SentAt).ToListAsync();

        List<QueryNotificationLogsResponse> response = logs.Select(n => new QueryNotificationLogsResponse
        {
            Id = n.Id,
            AlarmId = n.AlarmId,
            UserId = n.UserId,
            Symbol = n.Symbol,
            AlarmType = n.AlarmType,
            Channel = n.Channel.ToString().ToUpperInvariant(),
            TargetPrice = n.TargetPrice,
            TriggeredPrice = n.TriggeredPrice,
            TriggeredAt = n.TriggeredAt,
            SentAt = n.SentAt,
            IsSuccess = n.IsSuccess
        }).ToList();

        return Ok(response);
    }
}
