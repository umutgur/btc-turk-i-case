using Asp.Versioning;
using CryptoPriceAlarm.Api.BackgroundServices;
using CryptoPriceAlarm.Api.Models.Responses;
using Microsoft.AspNetCore.Mvc;

namespace CryptoPriceAlarm.Api.V1.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/symbols")]
[ApiExplorerSettings(GroupName = "v1")]
public class SymbolsV1Controller : ControllerBase
{
    private readonly PriceStore _priceStore;

    public SymbolsV1Controller(PriceStore priceStore)
    {
        _priceStore = priceStore;
    }

    [HttpGet("")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<QuerySymbolsResponse>))]
    public IActionResult QuerySymbols()
    {
        Dictionary<string, decimal> prices = _priceStore.GetAllPrices();

        List<QuerySymbolsResponse> response = prices.Select(p => new QuerySymbolsResponse
        {
            Symbol = p.Key,
            CurrentPrice = p.Value
        }).ToList();

        return Ok(response);
    }
}
