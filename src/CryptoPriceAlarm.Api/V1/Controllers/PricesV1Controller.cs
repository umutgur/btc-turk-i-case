using Asp.Versioning;
using CryptoPriceAlarm.Api.BackgroundServices;
using CryptoPriceAlarm.Api.V1.Models.Responses;
using Microsoft.AspNetCore.Mvc;

namespace CryptoPriceAlarm.Api.V1.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/prices")]
[ApiExplorerSettings(GroupName = "v1")]
public class PricesV1Controller : ControllerBase
{
    private readonly PriceStore _priceStore;

    public PricesV1Controller(PriceStore priceStore)
    {
        _priceStore = priceStore;
    }

    [HttpGet("")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<QueryPricesResponse>))]
    public IActionResult QueryPrices()
    {
        Dictionary<string, decimal> prices = _priceStore.GetAllPrices();

        List<QueryPricesResponse> response = prices.Select(p => new QueryPricesResponse
        {
            Symbol = p.Key,
            CurrentPrice = p.Value
        }).ToList();

        return Ok(response);
    }
}
