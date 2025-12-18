using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/[controller]")]
[Authorize(Roles = "Admin")]
public class AdminShippingFeesController(AppDbContext db) : ControllerBase
{
    public record ShippingFeeRuleDto(int Id, int ZoneId, string ZoneName, int CarrierId, string CarrierName, string CarrierCode, decimal BaseFee, string? Note);
    public record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
    public record UpsertShippingFeeRuleDto(int ZoneId, int CarrierId, decimal BaseFee, string? Note);

    [HttpGet]
    public async Task<ActionResult<Paged<ShippingFeeRuleDto>>> List(
        [FromQuery] int? zoneId,
        [FromQuery] int? carrierId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.ShippingFeeRules.AsNoTracking().AsQueryable();
        if (zoneId.HasValue) query = query.Where(r => r.ZoneId == zoneId.Value);
        if (carrierId.HasValue) query = query.Where(r => r.CarrierId == carrierId.Value);

        var total = await query.CountAsync();
        var rules = await query
            .OrderBy(r => r.ZoneId)
            .ThenBy(r => r.CarrierId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var zoneIds = rules.Select(r => r.ZoneId).Distinct().ToList();
        var carrierIds = rules.Select(r => r.CarrierId).Distinct().ToList();
        var zones = await db.ShippingZones.AsNoTracking().Where(z => zoneIds.Contains(z.Id)).ToDictionaryAsync(z => z.Id);
        var carriers = await db.ShippingCarriers.AsNoTracking().Where(c => carrierIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id);

        var items = rules.Select(r => new ShippingFeeRuleDto(
            r.Id,
            r.ZoneId,
            zones.TryGetValue(r.ZoneId, out var z) ? z.Name : "Unknown zone",
            r.CarrierId,
            carriers.TryGetValue(r.CarrierId, out var c) ? c.Name : "Unknown carrier",
            carriers.TryGetValue(r.CarrierId, out c) ? c.Code : string.Empty,
            r.BaseFee,
            r.Note
        )).ToList();

        return Ok(new Paged<ShippingFeeRuleDto>(items, page, pageSize, total));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ShippingFeeRuleDto>> Get([FromRoute] int id)
    {
        var rule = await db.ShippingFeeRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id);
        if (rule is null) return NotFound();
        var zone = await db.ShippingZones.AsNoTracking().FirstOrDefaultAsync(z => z.Id == rule.ZoneId);
        var carrier = await db.ShippingCarriers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == rule.CarrierId);
        return Ok(new ShippingFeeRuleDto(
            rule.Id,
            rule.ZoneId,
            zone?.Name ?? "Unknown zone",
            rule.CarrierId,
            carrier?.Name ?? "Unknown carrier",
            carrier?.Code ?? string.Empty,
            rule.BaseFee,
            rule.Note
        ));
    }

    [HttpPost]
    public async Task<ActionResult<ShippingFeeRuleDto>> Create([FromBody] UpsertShippingFeeRuleDto dto)
    {
        var zone = await db.ShippingZones.FirstOrDefaultAsync(z => z.Id == dto.ZoneId);
        if (zone is null) return BadRequest(new { message = "Zone not found." });
        var carrier = await db.ShippingCarriers.FirstOrDefaultAsync(c => c.Id == dto.CarrierId);
        if (carrier is null) return BadRequest(new { message = "Carrier not found." });

        if (await db.ShippingFeeRules.AnyAsync(r => r.ZoneId == dto.ZoneId && r.CarrierId == dto.CarrierId))
        {
            return Conflict(new { message = "Fee rule for this zone & carrier already exists." });
        }

        var entity = new ShippingFeeRule
        {
            ZoneId = dto.ZoneId,
            CarrierId = dto.CarrierId,
            BaseFee = dto.BaseFee,
            Note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim()
        };
        db.ShippingFeeRules.Add(entity);
        await db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = entity.Id }, new ShippingFeeRuleDto(
            entity.Id,
            entity.ZoneId,
            zone.Name,
            entity.CarrierId,
            carrier.Name,
            carrier.Code,
            entity.BaseFee,
            entity.Note
        ));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] UpsertShippingFeeRuleDto dto)
    {
        var entity = await db.ShippingFeeRules.FirstOrDefaultAsync(r => r.Id == id);
        if (entity is null) return NotFound();

        if (!await db.ShippingZones.AnyAsync(z => z.Id == dto.ZoneId))
            return BadRequest(new { message = "Zone not found." });
        if (!await db.ShippingCarriers.AnyAsync(c => c.Id == dto.CarrierId))
            return BadRequest(new { message = "Carrier not found." });

        var exists = await db.ShippingFeeRules.AnyAsync(r => r.ZoneId == dto.ZoneId && r.CarrierId == dto.CarrierId && r.Id != id);
        if (exists) return Conflict(new { message = "Fee rule for this zone & carrier already exists." });

        entity.ZoneId = dto.ZoneId;
        entity.CarrierId = dto.CarrierId;
        entity.BaseFee = dto.BaseFee;
        entity.Note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim();
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        var entity = await db.ShippingFeeRules.FirstOrDefaultAsync(r => r.Id == id);
        if (entity is null) return NotFound();
        db.ShippingFeeRules.Remove(entity);
        await db.SaveChangesAsync();
        return NoContent();
    }
}
