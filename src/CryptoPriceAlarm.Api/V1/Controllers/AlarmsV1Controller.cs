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
[Route("v{version:apiVersion}/alarms")]
[ApiExplorerSettings(GroupName = "v1")]
public class AlarmsV1Controller : ControllerBase
{
    private static readonly HashSet<string> SupportedSymbols = ["BTC", "ETH", "SOL"];

    private readonly AlarmDbContext _dbContext;
    private readonly ILogger<AlarmsV1Controller> _logger;

    public AlarmsV1Controller(AlarmDbContext dbContext, ILogger<AlarmsV1Controller> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    [HttpGet("")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<QueryAlarmsResponse>))]
    public async Task<IActionResult> QueryAlarms([FromQuery] QueryAlarmsRequest request)
    {
        IQueryable<Alarm> query = _dbContext.Alarms.Where(a => a.UserId == request.UserId);

        if (request.IsTriggered.HasValue)
        {
            query = query.Where(a => a.IsTriggered == request.IsTriggered.Value);
        }

        if (!string.IsNullOrEmpty(request.Symbol))
        {
            query = query.Where(a => a.Symbol == request.Symbol.ToUpperInvariant());
        }

        List<Alarm> alarms = await query.OrderByDescending(a => a.CreatedAt).ToListAsync();

        List<QueryAlarmsResponse> response = alarms.Select(a => new QueryAlarmsResponse
        {
            Id = a.Id,
            UserId = a.UserId,
            Symbol = a.Symbol,
            TargetPrice = a.TargetPrice,
            AlarmType = a.AlarmType,
            NotificationChannels = GetChannelNames(a.NotificationChannels),
            IsTriggered = a.IsTriggered,
            TriggeredPrice = a.TriggeredPrice,
            TriggeredAt = a.TriggeredAt,
            CreatedAt = a.CreatedAt
        }).ToList();

        return Ok(response);
    }

    [HttpPost("")]
    [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
    [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(CreateAlarmResponse))]
    public async Task<IActionResult> CreateAlarm([FromBody] CreateAlarmRequest request)
    {
        string symbol = request.Symbol.ToUpperInvariant();

        if (!SupportedSymbols.Contains(symbol))
        {
            return UnprocessableEntity(new ProblemDetails
            {
                Title = "Invalid Symbol",
                Detail = $"Symbol '{request.Symbol}' is not supported. Supported symbols: {string.Join(", ", SupportedSymbols)}"
            });
        }

        if (request.NotificationChannels.Count == 0)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid Request",
                Detail = "At least one notification channel must be selected."
            });
        }

        if (request.TargetPrice <= 0)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid Request",
                Detail = "Target price must be greater than zero."
            });
        }

        NotificationChannel channels = request.NotificationChannels
            .Aggregate(default(NotificationChannel), (current, channel) => current | channel);

        Alarm alarm = new Alarm
        {
            UserId = request.UserId,
            Symbol = symbol,
            TargetPrice = request.TargetPrice,
            AlarmType = request.AlarmType,
            NotificationChannels = channels,
            IsTriggered = false,
            CreatedAt = DateTime.UtcNow
        };

        _dbContext.Alarms.Add(alarm);
        await _dbContext.SaveChangesAsync();

        _logger.LogInformation("Alarm created: Id={AlarmId}, UserId={UserId}, Symbol={Symbol}, TargetPrice={TargetPrice}, Type={AlarmType}",
            alarm.Id, alarm.UserId, alarm.Symbol, alarm.TargetPrice, alarm.AlarmType);

        CreateAlarmResponse response = new CreateAlarmResponse
        {
            Id = alarm.Id,
            UserId = alarm.UserId,
            Symbol = alarm.Symbol,
            TargetPrice = alarm.TargetPrice,
            AlarmType = alarm.AlarmType,
            NotificationChannels = GetChannelNames(alarm.NotificationChannels),
            CreatedAt = alarm.CreatedAt
        };

        return Created(new Uri($"{alarm.Id}", UriKind.Relative), response);
    }

    [HttpGet("{id}")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(GetAlarmResponse))]
    public async Task<IActionResult> GetAlarm([FromRoute] long id)
    {
        Alarm? alarm = await _dbContext.Alarms.FindAsync(id);

        if (alarm is null)
        {
            return NotFound();
        }

        GetAlarmResponse response = new GetAlarmResponse
        {
            Id = alarm.Id,
            UserId = alarm.UserId,
            Symbol = alarm.Symbol,
            TargetPrice = alarm.TargetPrice,
            AlarmType = alarm.AlarmType,
            NotificationChannels = GetChannelNames(alarm.NotificationChannels),
            IsTriggered = alarm.IsTriggered,
            TriggeredPrice = alarm.TriggeredPrice,
            TriggeredAt = alarm.TriggeredAt,
            CreatedAt = alarm.CreatedAt
        };

        return Ok(response);
    }

    [HttpPatch("{id}")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(PatchAlarmResponse))]
    public async Task<IActionResult> PatchAlarm([FromRoute] long id, [FromBody] PatchAlarmRequest request)
    {
        Alarm? alarm = await _dbContext.Alarms.FindAsync(id);

        if (alarm is null)
        {
            return NotFound();
        }

        if (alarm.IsTriggered)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Alarm Already Triggered",
                Detail = "Cannot update a triggered alarm."
            });
        }

        if (request.NotificationChannels.Count == 0)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid Request",
                Detail = "At least one notification channel must be selected."
            });
        }

        NotificationChannel channels = request.NotificationChannels
            .Aggregate(default(NotificationChannel), (current, channel) => current | channel);

        alarm.NotificationChannels = channels;
        await _dbContext.SaveChangesAsync();

        _logger.LogInformation("Alarm updated: Id={AlarmId}, NewChannels={Channels}", alarm.Id, channels);

        PatchAlarmResponse response = new PatchAlarmResponse
        {
            Id = alarm.Id,
            UserId = alarm.UserId,
            Symbol = alarm.Symbol,
            TargetPrice = alarm.TargetPrice,
            AlarmType = alarm.AlarmType,
            NotificationChannels = GetChannelNames(alarm.NotificationChannels),
            CreatedAt = alarm.CreatedAt
        };

        return Ok(response);
    }

    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteAlarm([FromRoute] long id)
    {
        Alarm? alarm = await _dbContext.Alarms.FindAsync(id);

        if (alarm is not null && !alarm.IsTriggered)
        {
            _dbContext.Alarms.Remove(alarm);
            await _dbContext.SaveChangesAsync();

            _logger.LogInformation("Alarm deleted: Id={AlarmId}", alarm.Id);
        }

        return NoContent();
    }

    private static List<string> GetChannelNames(NotificationChannel channels)
    {
        List<string> names = [];

        if (channels.HasFlag(NotificationChannel.Email))
        {
            names.Add("EMAIL");
        }

        if (channels.HasFlag(NotificationChannel.Sms))
        {
            names.Add("SMS");
        }

        if (channels.HasFlag(NotificationChannel.Push))
        {
            names.Add("PUSH");
        }

        return names;
    }
}
