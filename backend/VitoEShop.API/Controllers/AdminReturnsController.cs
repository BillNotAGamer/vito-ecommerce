using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/returns")]
[Authorize(Roles = "Admin")]
public class AdminReturnsController(AppDbContext db) : ControllerBase
{
    public record ReturnListItem(
        long ReturnRequestId,
        string OrderNumber,
        string CustomerName,
        string Status,
        string Resolution,
        DateTime RequestedAtUtc,
        int ItemCount);

    public record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

    public record ReturnDetailItem(long OrderItemId, string Title, string Sku, string? Size, string? Color, int Quantity);

    public record ReturnDetailDto(
        long ReturnRequestId,
        string OrderNumber,
        string CustomerName,
        string CustomerEmail,
        string Status,
        string Resolution,
        string ReasonCategory,
        string? ReasonDetails,
        DateTime RequestedAtUtc,
        DateTime? ProcessedAtUtc,
        DateTime? CompletedAtUtc,
        DateTime? CancelledAtUtc,
        string? AdminNotes,
        IReadOnlyList<ReturnDetailItem> Items);

    public record UpdateReturnStatusDto(string Status, string? AdminNotes);

    [HttpGet]
    public async Task<ActionResult<Paged<ReturnListItem>>> List(
        [FromQuery] string? status,
        [FromQuery] string? q,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.ReturnRequests.AsNoTracking()
            .Include(r => r.Order)
            .Include(r => r.Customer)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(r => r.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(r =>
                (r.Order != null && r.Order.OrderNumber.Contains(term)) ||
                (r.Customer != null && (r.Customer.Email.Contains(term) || r.Customer.FullName.Contains(term))));
        }


        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(r => r.RequestedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(r => new ReturnListItem(
                r.ReturnRequestId,
                r.Order != null ? r.Order.OrderNumber : $"Order #{r.OrderId}",
                r.Customer != null ? r.Customer.FullName : "Customer",
                r.Status,
                r.Resolution,
                r.RequestedAtUtc,
                r.Items.Count))
            .ToListAsync();

        return Ok(new Paged<ReturnListItem>(items, page, pageSize, total));
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<ReturnDetailDto>> Detail([FromRoute] long id)
    {
        var request = await db.ReturnRequests.AsNoTracking()
            .Include(r => r.Customer)
            .Include(r => r.Order)
            .Include(r => r.Items)
                .ThenInclude(i => i.OrderItem)
            .FirstOrDefaultAsync(r => r.ReturnRequestId == id);
        if (request is null) return NotFound();

        var dto = new ReturnDetailDto(
            request.ReturnRequestId,
            request.Order?.OrderNumber ?? $"Order #{request.OrderId}",
            request.Customer?.FullName ?? "Customer",
            request.Customer?.Email ?? string.Empty,
            request.Status,
            request.Resolution,
            request.ReasonCategory,
            request.ReasonDetails,
            request.RequestedAtUtc,
            request.ProcessedAtUtc,
            request.CompletedAtUtc,
            request.CancelledAtUtc,
            request.AdminNotes,
            request.Items.Select(i => new ReturnDetailItem(
                i.OrderItemId,
                i.OrderItem?.Title ?? "Item",
                i.OrderItem?.Sku ?? string.Empty,
                i.OrderItem?.Size,
                i.OrderItem?.Color,
                i.Quantity)).ToList());

        return Ok(dto);
    }

    [HttpPut("{id:long}/status")]
    public async Task<IActionResult> UpdateStatus([FromRoute] long id, [FromBody] UpdateReturnStatusDto dto)
    {
        var request = await db.ReturnRequests
            .Include(r => r.Items)
                .ThenInclude(i => i.OrderItem)
            .FirstOrDefaultAsync(r => r.ReturnRequestId == id);
        if (request is null) return NotFound();

        var status = NormalizeStatus(dto.Status);
        if (status is null)
        {
            return BadRequest(new { message = "Invalid status." });
        }

        request.Status = status;
        request.AdminNotes = string.IsNullOrWhiteSpace(dto.AdminNotes) ? null : dto.AdminNotes.Trim();

        if (status.Equals("Approved", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("Processing", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("Rejected", StringComparison.OrdinalIgnoreCase))
        {
            request.ProcessedAtUtc = DateTime.UtcNow;
        }

        if (status.Equals("Completed", StringComparison.OrdinalIgnoreCase))
        {
            request.CompletedAtUtc = DateTime.UtcNow;
            await RestockInventoryAsync(request);
        }
        else
        {
            request.CompletedAtUtc = null;
        }

        if (status.Equals("Rejected", StringComparison.OrdinalIgnoreCase))
        {
            request.CompletedAtUtc = null;
        }

        if (status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            request.CancelledAtUtc = DateTime.UtcNow;
        }
        else
        {
            request.CancelledAtUtc = null;
        }

        await db.SaveChangesAsync();
        return NoContent();
    }

    private static string? NormalizeStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return null;
        var normalized = status.Trim();
        return normalized is "Requested" or "Approved" or "Processing" or "Rejected" or "Completed" or "Cancelled"
            ? normalized
            : null;
    }

    private async Task RestockInventoryAsync(ReturnRequest request)
    {
        foreach (var item in request.Items)
        {
            var variantId = item.OrderItem?.VariantId ?? 0;
            if (variantId == 0) continue;
            var inventory = await db.Inventory.FirstOrDefaultAsync(i => i.VariantId == variantId && i.WarehouseId == 1);
            if (inventory == null)
            {
                inventory = new Inventory
                {
                    WarehouseId = 1,
                    VariantId = variantId,
                    OnHand = item.Quantity,
                    Reserved = 0,
                    UpdatedAtUtc = DateTime.UtcNow
                };
                db.Inventory.Add(inventory);
            }
            else
            {
                inventory.OnHand += item.Quantity;
                inventory.UpdatedAtUtc = DateTime.UtcNow;
            }
        }
    }
}
