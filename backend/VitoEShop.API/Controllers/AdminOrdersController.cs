using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/orders")]
[Authorize(Roles = "Admin")]
public class AdminOrdersController(AppDbContext db) : ControllerBase
{
    public record OrderSummaryDto(
        long OrderId,
        string OrderNumber,
        DateTime PlacedAtUtc,
        string Status,
        string PaymentStatus,
        decimal GrandTotal,
        string? CustomerName
    );

    public record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

    [HttpGet]
    public async Task<ActionResult<Paged<OrderSummaryDto>>> List(
        [FromQuery] string? status,
        [FromQuery] string? paymentStatus,
        [FromQuery] string? q,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var orders = db.Orders.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status))
            orders = orders.Where(o => o.Status == status);
        if (!string.IsNullOrWhiteSpace(paymentStatus))
            orders = orders.Where(o => o.PaymentStatus == paymentStatus);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            orders = orders.Where(o =>
                o.OrderNumber.Contains(term) ||
                o.Email.Contains(term) ||
                (o.Phone != null && o.Phone.Contains(term)) ||
                o.ShipToName.Contains(term));
        }

        var total = await orders.CountAsync();
        var items = await orders
            .OrderByDescending(o => o.PlacedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var customerIds = items.Select(o => o.CustomerId).Distinct().ToList();
        var customerNames = await db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.CustomerId))
            .ToDictionaryAsync(c => c.CustomerId, c => c.FullName);

        var dtos = items.Select(o => new OrderSummaryDto(
            o.OrderId,
            o.OrderNumber,
            o.PlacedAtUtc,
            o.Status,
            o.PaymentStatus,
            o.GrandTotal,
            customerNames.TryGetValue(o.CustomerId, out var name) ? name : null
        )).ToList();

        return Ok(new Paged<OrderSummaryDto>(dtos, page, pageSize, total));
    }

    public record OrderItemDto(
        long OrderItemId,
        string Title,
        string Sku,
        string? Size,
        string? Color,
        decimal Price,
        int Quantity,
        decimal LineTotal
    );

    public record OrderDetailDto(
        long OrderId,
        string OrderNumber,
        DateTime PlacedAtUtc,
        string Status,
        string PaymentStatus,
        string PaymentMethodCode,
        string Email,
        string? Phone,
        string ShipToName,
        string ShipToAddress,
        string? ShipToProvince,
        string? ShipToDistrict,
        string? ShipToWard,
        decimal Subtotal,
        decimal DiscountTotal,
        decimal ShippingFee,
        decimal TaxTotal,
        decimal GrandTotal,
        string? VoucherCode,
        string? ShippingCarrierCode,
        int? ShippingZoneId,
        string? TrackingNumber,
        IReadOnlyList<OrderItemDto> Items
    );

    [HttpGet("{id:long}")]
    public async Task<ActionResult<OrderDetailDto>> Detail([FromRoute] long id)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.OrderId == id);
        if (order is null) return NotFound();

        var items = await db.OrderItems.AsNoTracking()
            .Where(i => i.OrderId == order.OrderId)
            .Select(i => new OrderItemDto(i.OrderItemId, i.Title, i.Sku, i.Size, i.Color, i.Price, i.Quantity, i.LineTotal))
            .ToListAsync();

        var dto = new OrderDetailDto(
            order.OrderId,
            order.OrderNumber,
            order.PlacedAtUtc,
            order.Status,
            order.PaymentStatus,
            order.PaymentMethodCode,
            order.Email,
            order.Phone,
            order.ShipToName,
            order.ShipToAddress,
            order.ShipToProvince,
            order.ShipToDistrict,
            order.ShipToWard,
            order.Subtotal,
            order.DiscountTotal,
            order.ShippingFee,
            order.TaxTotal,
            order.GrandTotal,
            order.VoucherCode,
            order.ShippingCarrierCode,
            order.ShippingZoneId,
            order.TrackingNumber,
            items
        );

        return Ok(dto);
    }

    public record UpdateStatusDto(
        string Status,
        string? PaymentStatus,
        string? TrackingNumber,
        string? ShippingCarrierCode
    );

    [HttpPut("{id:long}/status")]
    public async Task<IActionResult> UpdateStatus([FromRoute] long id, [FromBody] UpdateStatusDto dto)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.OrderId == id);
        if (order is null) return NotFound();

        if (!string.IsNullOrWhiteSpace(dto.Status))
        {
            order.Status = dto.Status;
            var now = DateTime.UtcNow;
            if (dto.Status.Equals("Confirmed", StringComparison.OrdinalIgnoreCase))
                order.ConfirmedAtUtc = now;
            else if (dto.Status.Equals("Shipped", StringComparison.OrdinalIgnoreCase))
                order.ShippedAtUtc = now;
            else if (dto.Status.Equals("Delivered", StringComparison.OrdinalIgnoreCase))
                order.DeliveredAtUtc = now;
            else if (dto.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
                order.CancelledAtUtc = now;
        }

        if (!string.IsNullOrWhiteSpace(dto.PaymentStatus))
        {
            order.PaymentStatus = dto.PaymentStatus;
            if (dto.PaymentStatus.Equals("Paid", StringComparison.OrdinalIgnoreCase))
            {
                order.PaymentStatus = "Paid";
            }
        }

        if (!string.IsNullOrWhiteSpace(dto.TrackingNumber))
            order.TrackingNumber = dto.TrackingNumber.Trim();
        if (!string.IsNullOrWhiteSpace(dto.ShippingCarrierCode))
            order.ShippingCarrierCode = dto.ShippingCarrierCode.Trim();

        order.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return NoContent();
    }
}
