using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using VitoEShop.API.Extensions;
using static VitoEShop.API.Models.Entities;
using System.Text.Json;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CartController(AppDbContext db) : ControllerBase
{
    public record CartQuoteItemDto(long VariantId, int Quantity);
    public record PriceQuoteRequest(List<CartQuoteItemDto> Items, string? VoucherCode, string? Province, string? ShippingCarrierCode);
    public record QuoteLine(long VariantId, long ProductId, string Title, string Sku, string? Size, string? Color, decimal Price, int Quantity, decimal LineTotal, int Stock, string? ImageUrl);
    public record PriceQuoteResponse(List<QuoteLine> Lines, decimal Subtotal, decimal DiscountTotal, decimal ShippingFee, decimal GrandTotal, string? VoucherCode, int? ShippingZoneId, string? ShippingCarrierCode);

    [HttpPost("price")]
    public async Task<ActionResult<PriceQuoteResponse>> Price([FromBody] PriceQuoteRequest req)
    {
        if (req.Items is null || req.Items.Count == 0) return Ok(new PriceQuoteResponse(new(), 0, 0, 0, 0, req.VoucherCode, null, req.ShippingCarrierCode));

        var variantIds = req.Items.Select(i => i.VariantId).Distinct().ToList();
        var variants = await db.ProductVariants.AsNoTracking()
            .Where(v => variantIds.Contains(v.VariantId) && v.IsActive)
            .Select(v => new { v.VariantId, v.ProductId, v.Sku, v.Size, v.Color, v.Price })
            .ToDictionaryAsync(v => v.VariantId);

        var productIds = variants.Values.Select(v => v.ProductId).Distinct().ToList();
        var products = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.ProductId))
            .Select(p => new { p.ProductId, p.Title })
            .ToDictionaryAsync(p => p.ProductId);

        var stocks = await db.Inventory.AsNoTracking()
            .Where(inv => variantIds.Contains(inv.VariantId))
            .GroupBy(inv => inv.VariantId)
            .Select(g => new { VariantId = g.Key, Stock = g.Sum(x => x.OnHand - x.Reserved) })
            .ToDictionaryAsync(x => x.VariantId, x => x.Stock);

        var rawImages = await db.ProductImages.AsNoTracking()
            .Where(i => productIds.Contains(i.ProductId))
            .OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder)
            .GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Url = g.First().Url })
            .ToListAsync();
        var images = rawImages.ToDictionary(x => x.ProductId, x => ImageUrlHelper.ResolveImageUrl(Request, x.Url));

        var lines = new List<QuoteLine>();
        foreach (var item in req.Items)
        {
            if (!variants.TryGetValue(item.VariantId, out var v)) continue;
            var prod = products[v.ProductId];
            var qty = Math.Max(1, item.Quantity);
            var price = v.Price;
            var stock = stocks.TryGetValue(item.VariantId, out var s) ? s : 0;
            var imageUrl = images.TryGetValue(v.ProductId, out var u) ? u : null;
            lines.Add(new QuoteLine(v.VariantId, v.ProductId, prod.Title, v.Sku, v.Size, v.Color, price, qty, price * qty, stock, imageUrl));
        }

        var subtotal = lines.Sum(l => l.LineTotal);
        decimal discount = 0;
        if (!string.IsNullOrWhiteSpace(req.VoucherCode))
        {
            var code = req.VoucherCode.Trim();
            var voucher = await db.Vouchers.AsNoTracking().FirstOrDefaultAsync(v => v.VoucherCode == code && v.IsActive);
            if (voucher != null)
            {
                // Simple percent/amount logic: Type: "percent" or "amount"
                if (voucher.Type.Equals("percent", StringComparison.OrdinalIgnoreCase))
                {
                    discount = Math.Round(subtotal * (voucher.DiscountValue / 100m), 0);
                    if (voucher.MaxDiscount.HasValue) discount = Math.Min(discount, voucher.MaxDiscount.Value);
                }
                else
                {
                    discount = voucher.DiscountValue;
                }
                if (voucher.MinOrderValue.HasValue && subtotal < voucher.MinOrderValue.Value)
                {
                    discount = 0; // not eligible
                }
                discount = Math.Min(discount, subtotal);
            }
        }

        var carrierCode = NormalizeCode(req.ShippingCarrierCode ?? "GHN");
        var shippingQuote = await ResolveShippingFeeAsync(req.Province, carrierCode);
        var shipping = shippingQuote.Fee;
        var grand = subtotal - discount + shipping;

        return Ok(new PriceQuoteResponse(lines, subtotal, discount, shipping, grand, req.VoucherCode, shippingQuote.Zone?.Id, shippingQuote.Carrier?.Code));
    }

    private record ShippingQuote(ShippingZone? Zone, ShippingCarrier? Carrier, decimal Fee);

    private async Task<ShippingQuote> ResolveShippingFeeAsync(string? province, string carrierCode)
    {
        var normalizedCarrier = NormalizeCode(carrierCode);
        var carrier = await db.ShippingCarriers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Code == normalizedCarrier && c.IsActive);
        if (carrier is null)
        {
            return new ShippingQuote(null, null, 0);
        }

        var zones = await db.ShippingZones.AsNoTracking().ToListAsync();
        var zone = FindBestZone(zones, province);
        ShippingFeeRule? rule = null;
        if (zone != null)
        {
            rule = await db.ShippingFeeRules.AsNoTracking()
                .FirstOrDefaultAsync(r => r.ZoneId == zone.Id && r.CarrierId == carrier.Id);
        }

        if (rule == null)
        {
            var catchAllZone = zones.FirstOrDefault(IsCatchAllZone);
            if (catchAllZone != null)
            {
                rule = await db.ShippingFeeRules.AsNoTracking()
                    .FirstOrDefaultAsync(r => r.ZoneId == catchAllZone.Id && r.CarrierId == carrier.Id);
                zone ??= catchAllZone;
            }
        }

        var fee = rule?.BaseFee ?? 0;
        return new ShippingQuote(zone, carrier, fee);
    }

    private static ShippingZone? FindBestZone(IEnumerable<ShippingZone> zones, string? province)
    {
        var normalizedProvince = (province ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalizedProvince))
        {
            return zones.FirstOrDefault(IsCatchAllZone);
        }

        foreach (var zone in zones)
        {
            var provinces = ParseProvinceList(zone.Provinces);
            if (provinces.Any(p => string.Equals(p, normalizedProvince, StringComparison.OrdinalIgnoreCase)))
            {
                return zone;
            }
        }

        return zones.FirstOrDefault(IsCatchAllZone);
    }

    private static bool IsCatchAllZone(ShippingZone zone)
    {
        var provinces = ParseProvinceList(zone.Provinces);
        return provinces.Any(p => p == "*" || p.Equals("all", StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> ParseProvinceList(string? raw)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return list;
        var trimmed = raw.Trim();
        try
        {
            if (trimmed.StartsWith("["))
            {
                var parsed = JsonSerializer.Deserialize<List<string>>(trimmed);
                if (parsed != null) list.AddRange(parsed);
            }
            else
            {
                list.AddRange(trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
        }
        catch
        {
            list.AddRange(trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        return list.Select(p => p.Trim().ToLowerInvariant()).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
    }

    private static string NormalizeCode(string? raw) =>
        (raw ?? string.Empty).Trim().ToUpperInvariant();
}
