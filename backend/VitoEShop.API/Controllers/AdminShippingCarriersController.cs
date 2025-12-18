using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/[controller]")]
[Authorize(Roles = "Admin")]
public class AdminShippingCarriersController(AppDbContext db) : ControllerBase
{
    public record ShippingCarrierDto(int Id, string Name, string Code, bool IsActive);
    public record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
    public record UpsertShippingCarrierDto(string Name, string Code, bool IsActive);

    [HttpGet]
    public async Task<ActionResult<Paged<ShippingCarrierDto>>> List(
        [FromQuery] string? q,
        [FromQuery] bool? isActive,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.ShippingCarriers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(c => c.Name.Contains(term) || c.Code.Contains(term));
        }
        if (isActive.HasValue)
        {
            query = query.Where(c => c.IsActive == isActive.Value);
        }

        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(c => c.IsActive)
            .ThenBy(c => c.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new ShippingCarrierDto(c.Id, c.Name, c.Code, c.IsActive))
            .ToListAsync();

        return Ok(new Paged<ShippingCarrierDto>(items, page, pageSize, total));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ShippingCarrierDto>> Get([FromRoute] int id)
    {
        var carrier = await db.ShippingCarriers.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new ShippingCarrierDto(c.Id, c.Name, c.Code, c.IsActive))
            .FirstOrDefaultAsync();
        return carrier is null ? NotFound() : Ok(carrier);
    }

    [HttpPost]
    public async Task<ActionResult<ShippingCarrierDto>> Create([FromBody] UpsertShippingCarrierDto dto)
    {
        var code = NormalizeCode(dto.Code);
        if (await db.ShippingCarriers.AnyAsync(c => c.Code == code))
        {
            return Conflict(new { message = "Code already exists." });
        }

        var entity = new ShippingCarrier
        {
            Name = dto.Name.Trim(),
            Code = code,
            IsActive = dto.IsActive
        };
        db.ShippingCarriers.Add(entity);
        await db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = entity.Id }, new ShippingCarrierDto(entity.Id, entity.Name, entity.Code, entity.IsActive));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] UpsertShippingCarrierDto dto)
    {
        var entity = await db.ShippingCarriers.FirstOrDefaultAsync(c => c.Id == id);
        if (entity is null) return NotFound();

        var code = NormalizeCode(dto.Code);
        if (!code.Equals(entity.Code, StringComparison.OrdinalIgnoreCase))
        {
            var exists = await db.ShippingCarriers.AnyAsync(c => c.Code == code && c.Id != id);
            if (exists) return Conflict(new { message = "Code already exists." });
            entity.Code = code;
        }

        entity.Name = dto.Name.Trim();
        entity.IsActive = dto.IsActive;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        var entity = await db.ShippingCarriers.FirstOrDefaultAsync(c => c.Id == id);
        if (entity is null) return NotFound();

        entity.IsActive = false;
        await db.SaveChangesAsync();
        return NoContent();
    }

    private static string NormalizeCode(string? raw) =>
        (raw ?? string.Empty).Trim().ToUpperInvariant();
}
