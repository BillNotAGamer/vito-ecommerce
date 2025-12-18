using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/[controller]")]
[Authorize(Roles = "Admin")]
public class AdminReportsController(AppDbContext db) : ControllerBase
{
    public record OverviewDto(
        decimal TotalRevenue,
        int TotalOrders,
        decimal AverageOrderValue,
        int NewCustomers,
        int ReturningCustomers,
        Dictionary<string, int> OrdersByStatus);

    [HttpGet("overview")]
    public async Task<ActionResult<OverviewDto>> Overview([FromQuery] string? from, [FromQuery] string? to)
    {
        var (fromDate, toExclusive) = ResolveRange(from, to);

        var ordersInRange = db.Orders.AsNoTracking()
            .Where(o => o.PlacedAtUtc >= fromDate && o.PlacedAtUtc < toExclusive);

        var totalRevenue = await ordersInRange.SumAsync(o => (decimal?)o.GrandTotal) ?? 0m;
        var totalOrders = await ordersInRange.CountAsync();
        var averageOrderValue = totalOrders > 0 ? Math.Round(totalRevenue / totalOrders, 2) : 0m;

        var newCustomers = await db.Customers.AsNoTracking()
            .CountAsync(c => c.CreatedAtUtc >= fromDate && c.CreatedAtUtc < toExclusive);

        var customersInRange = await ordersInRange.Select(o => o.CustomerId).Distinct().ToListAsync();
        var returningCustomers = customersInRange.Count == 0
            ? 0
            : await db.Orders.AsNoTracking()
                .Where(o => customersInRange.Contains(o.CustomerId) && o.PlacedAtUtc < fromDate)
                .Select(o => o.CustomerId)
                .Distinct()
                .CountAsync();

        var statusCounts = await ordersInRange
            .GroupBy(o => o.Status)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync();
        var ordersByStatus = statusCounts.ToDictionary(x => x.Key, x => x.Count);

        var dto = new OverviewDto(
            totalRevenue,
            totalOrders,
            averageOrderValue,
            newCustomers,
            returningCustomers,
            ordersByStatus);

        return Ok(dto);
    }

    public record RevenuePointDto(string Label, decimal Revenue, int Orders);

    [HttpGet("revenue")]
    public async Task<ActionResult<IEnumerable<RevenuePointDto>>> RevenueTimeseries(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] string? granularity = "day")
    {
        var (fromDate, toExclusive) = ResolveRange(from, to);
        var mode = NormalizeGranularity(granularity);

        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.PlacedAtUtc >= fromDate && o.PlacedAtUtc < toExclusive)
            .Select(o => new { o.PlacedAtUtc, o.GrandTotal })
            .ToListAsync();

        var grouped = orders
            .GroupBy(o => mode switch
            {
                "week" => StartOfWeek(o.PlacedAtUtc.Date),
                "month" => new DateTime(o.PlacedAtUtc.Year, o.PlacedAtUtc.Month, 1),
                _ => o.PlacedAtUtc.Date
            })
            .OrderBy(g => g.Key)
            .Select(g => new RevenuePointDto(
                FormatLabel(mode, g.Key),
                g.Sum(x => x.GrandTotal),
                g.Count()))
            .ToList();

        return Ok(grouped);
    }

    public record BestProductDto(long ProductId, string ProductName, string? Sku, int TotalQuantity, decimal TotalRevenue);

    [HttpGet("best-products")]
    public async Task<ActionResult<IEnumerable<BestProductDto>>> BestProducts(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] int take = 10)
    {
        var (fromDate, toExclusive) = ResolveRange(from, to);
        take = Math.Clamp(take, 1, 100);

        var grouped = await db.OrderItems.AsNoTracking()
            .Join(db.Orders.AsNoTracking(), oi => oi.OrderId, o => o.OrderId, (oi, o) => new { OrderItem = oi, Order = o })
            .Where(x => x.Order.PlacedAtUtc >= fromDate && x.Order.PlacedAtUtc < toExclusive)
            .GroupBy(x => x.OrderItem.ProductId)
            .Select(g => new
            {
                ProductId = g.Key,
                TotalQuantity = g.Sum(x => x.OrderItem.Quantity),
                TotalRevenue = g.Sum(x => x.OrderItem.LineTotal),
                SampleName = g.Max(x => x.OrderItem.Title),
                SampleSku = g.Max(x => x.OrderItem.Sku)
            })
            .OrderByDescending(x => x.TotalQuantity)
            .ThenByDescending(x => x.TotalRevenue)
            .Take(take)
            .ToListAsync();

        var productIds = grouped.Select(g => g.ProductId).ToList();
        var productMeta = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.ProductId))
            .ToDictionaryAsync(p => p.ProductId, p => new { p.Title, p.Sku });

        var result = grouped
            .Select(g =>
            {
                var hasProduct = productMeta.TryGetValue(g.ProductId, out var p);
                var name = hasProduct ? p!.Title : g.SampleName;
                var sku = hasProduct ? p!.Sku : g.SampleSku;
                return new BestProductDto(g.ProductId, name ?? "Product", sku, g.TotalQuantity, g.TotalRevenue);
            })
            .ToList();

        return Ok(result);
    }

    public record TopCustomerDto(
        Guid CustomerId,
        string Name,
        string Email,
        int TotalOrders,
        decimal TotalRevenue,
        string? CustomerTier);

    [HttpGet("top-customers")]
    public async Task<ActionResult<IEnumerable<TopCustomerDto>>> TopCustomers(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] int take = 10)
    {
        var (fromDate, toExclusive) = ResolveRange(from, to);
        take = Math.Clamp(take, 1, 100);

        var aggregates = await db.Orders.AsNoTracking()
            .Where(o => o.PlacedAtUtc >= fromDate && o.PlacedAtUtc < toExclusive)
            .GroupBy(o => o.CustomerId)
            .Select(g => new
            {
                CustomerId = g.Key,
                TotalRevenue = g.Sum(o => o.GrandTotal),
                TotalOrders = g.Count(),
                SampleEmail = g.Max(o => o.Email)
            })
            .OrderByDescending(x => x.TotalRevenue)
            .Take(take)
            .ToListAsync();

        var customerIds = aggregates.Select(a => a.CustomerId).ToList();
        var customerInfo = await db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.CustomerId))
            .ToDictionaryAsync(c => c.CustomerId, c => new { c.FullName, c.Email });

        var tierInfo = await db.CustomerTiers.AsNoTracking()
            .Where(t => customerIds.Contains(t.CustomerId))
            .ToDictionaryAsync(t => t.CustomerId, t => t.TierCode);

        var result = aggregates
            .Select(a =>
            {
                var name = customerInfo.TryGetValue(a.CustomerId, out var c) ? c.FullName : null;
                var email = customerInfo.TryGetValue(a.CustomerId, out var c2) ? c2.Email : a.SampleEmail;
                var tier = tierInfo.TryGetValue(a.CustomerId, out var t) ? t : null;
                return new TopCustomerDto(a.CustomerId, name ?? "Customer", email ?? string.Empty, a.TotalOrders, a.TotalRevenue, tier);
            })
            .ToList();

        return Ok(result);
    }

    public record LowStockItemDto(long VariantId, long ProductId, string ProductName, string? Sku, int Available);
    public record InventorySummaryDto(
        int TotalProducts,
        int TotalOutOfStockProducts,
        IReadOnlyList<LowStockItemDto> LowStockProducts);

    [HttpGet("inventory-summary")]
    public async Task<ActionResult<InventorySummaryDto>> InventorySummary()
    {
        const int lowStockThreshold = 5;

        var variants = await db.ProductVariants.AsNoTracking().ToListAsync();
        var variantIds = variants.Select(v => v.VariantId).ToList();
        var inventoryLookup = await db.Inventory.AsNoTracking()
            .Where(i => variantIds.Contains(i.VariantId))
            .GroupBy(i => i.VariantId)
            .Select(g => new { g.Key, Available = g.Sum(x => x.OnHand) - g.Sum(x => x.Reserved) })
            .ToDictionaryAsync(x => x.Key, x => x.Available);

        var productIds = variants.Select(v => v.ProductId).Distinct().ToList();
        var productNames = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.ProductId))
            .ToDictionaryAsync(p => p.ProductId, p => new { p.Title, p.Sku });

        var lowStock = variants
            .Select(v =>
            {
                var available = inventoryLookup.TryGetValue(v.VariantId, out var qty) ? qty : 0;
                var product = productNames.TryGetValue(v.ProductId, out var p) ? p : null;
                return new LowStockItemDto(
                    v.VariantId,
                    v.ProductId,
                    product?.Title ?? "Product",
                    v.Sku ?? product?.Sku,
                    available);
            })
            .Where(x => x.Available < lowStockThreshold)
            .OrderBy(x => x.Available)
            .Take(25)
            .ToList();

        var totalOutOfStock = variants.Count(v =>
        {
            var available = inventoryLookup.TryGetValue(v.VariantId, out var qty) ? qty : 0;
            return available <= 0;
        });

        var dto = new InventorySummaryDto(
            TotalProducts: await db.Products.CountAsync(),
            TotalOutOfStockProducts: totalOutOfStock,
            LowStockProducts: lowStock);

        return Ok(dto);
    }

    private static (DateTime From, DateTime ToExclusive) ResolveRange(string? from, string? to)
    {
        var today = DateTime.UtcNow.Date;
        var toDate = TryParseDate(to) ?? today;
        var fromDate = TryParseDate(from) ?? toDate.AddDays(-30);

        if (fromDate > toDate)
        {
            (fromDate, toDate) = (toDate, fromDate);
        }

        return (fromDate, toDate.AddDays(1));
    }

    private static DateTime? TryParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
        {
            return date.Date;
        }
        return null;
    }

    private static string NormalizeGranularity(string? value) =>
        value?.ToLowerInvariant() switch
        {
            "week" => "week",
            "month" => "month",
            _ => "day"
        };

    private static DateTime StartOfWeek(DateTime date)
    {
        var diff = (7 + (date.DayOfWeek - DayOfWeek.Monday)) % 7;
        return date.AddDays(-diff).Date;
    }

    private static string FormatLabel(string granularity, DateTime periodStart) =>
        granularity switch
        {
            "week" => periodStart.ToString("yyyy-MM-dd"),
            "month" => periodStart.ToString("yyyy-MM"),
            _ => periodStart.ToString("yyyy-MM-dd")
        };
}
