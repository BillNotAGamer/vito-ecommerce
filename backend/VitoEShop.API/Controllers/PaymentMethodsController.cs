using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/payment-methods")]
public class PaymentMethodsController(AppDbContext db) : ControllerBase
{
    public record PaymentMethodDto(int Id, string Name, string Code, string? Description);

    [HttpGet]
    public async Task<ActionResult<IEnumerable<PaymentMethodDto>>> ListActive()
    {
        var items = await db.PaymentMethods.AsNoTracking()
            .Where(m => m.IsActive)
            .OrderBy(m => m.Name)
            .Select(m => new PaymentMethodDto(m.Id, m.Name, m.Code, m.Description))
            .ToListAsync();
        return Ok(items);
    }
}
