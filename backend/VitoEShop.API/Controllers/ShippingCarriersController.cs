using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/shipping/carriers")]
public class ShippingCarriersController(AppDbContext db) : ControllerBase
{
    public record ShippingCarrierDto(int Id, string Name, string Code);

    [HttpGet]
    public async Task<ActionResult<IEnumerable<ShippingCarrierDto>>> ListActive()
    {
        var carriers = await db.ShippingCarriers.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .Select(c => new ShippingCarrierDto(c.Id, c.Name, c.Code))
            .ToListAsync();
        return Ok(carriers);
    }
}
