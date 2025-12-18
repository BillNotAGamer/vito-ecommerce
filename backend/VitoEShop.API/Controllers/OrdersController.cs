using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class OrdersController(AppDbContext db) : ControllerBase
{
    public record CheckoutLineItemDto(long VariantId, int Quantity);
    public record CheckoutRequest(
        string FullName,
        string Email,
        string Phone,
        string Address,
        string? Province,
        string? District,
        string? Ward,
        string PaymentMethodCode,
        string ShippingCarrierCode,
        string? VoucherCode,
        decimal? ShippingFee,
        List<CheckoutLineItemDto> Items
    );
    public record CheckoutResult(long OrderId, string OrderNumber, decimal ShippingFee, int? ShippingZoneId);

    [HttpPost]
    public async Task<ActionResult<CheckoutResult>> PlaceOrder([FromBody] CheckoutRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.FullName) || string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Address))
            return BadRequest(new { message = "Missing required fields" });
        if (req.Items == null || req.Items.Count == 0) return BadRequest(new { message = "Cart is empty" });

        // Load variants
        var variantIds = req.Items.Select(i => i.VariantId).Distinct().ToList();
        var variants = await db.ProductVariants.Where(v => variantIds.Contains(v.VariantId) && v.IsActive).ToListAsync();
        if (variants.Count != variantIds.Count) return BadRequest(new { message = "Some items are invalid" });

        var products = await db.Products.Where(p => variants.Select(v => v.ProductId).Distinct().Contains(p.ProductId)).ToDictionaryAsync(p => p.ProductId);

        // Check stock and compute totals
        var invStocks = await db.Inventory.Where(i => variantIds.Contains(i.VariantId)).GroupBy(i => i.VariantId)
            .Select(g => new { VariantId = g.Key, Stock = g.Sum(x => x.OnHand - x.Reserved) }).ToDictionaryAsync(x => x.VariantId, x => x.Stock);

        decimal subtotal = 0;
        var orderItems = new List<OrderItem>();
        foreach (var item in req.Items)
        {
            var variant = variants.First(v => v.VariantId == item.VariantId);
            var qty = Math.Max(1, item.Quantity);
            var available = invStocks.TryGetValue(variant.VariantId, out var s) ? s : 0;
            if (qty > available) return BadRequest(new { message = $"Variant {variant.Sku} out of stock" });

            var product = products[variant.ProductId];
            var price = variant.Price;
            subtotal += price * qty;
            orderItems.Add(new OrderItem
            {
                ProductId = product.ProductId,
                VariantId = variant.VariantId,
                Title = product.Title,
                Sku = variant.Sku,
                Size = variant.Size,
                Color = variant.Color,
                Price = price,
                Quantity = qty,
                LineTotal = price * qty
            });
        }

        // Voucher
        decimal discount = 0;
        if (!string.IsNullOrWhiteSpace(req.VoucherCode))
        {
            var code = req.VoucherCode.Trim();
            var voucher = await db.Vouchers.AsNoTracking().FirstOrDefaultAsync(v => v.VoucherCode == code && v.IsActive);
            if (voucher != null)
            {
                if (voucher.MinOrderValue.HasValue && subtotal < voucher.MinOrderValue.Value) { }
                else if (voucher.Type.Equals("percent", StringComparison.OrdinalIgnoreCase))
                {
                    discount = Math.Round(subtotal * (voucher.DiscountValue / 100m), 0);
                    if (voucher.MaxDiscount.HasValue) discount = Math.Min(discount, voucher.MaxDiscount.Value);
                }
                else
                {
                    discount = voucher.DiscountValue;
                }
                discount = Math.Min(discount, subtotal);
            }
        }

        var paymentCode = NormalizeCode(req.PaymentMethodCode ?? "COD");
        var paymentMethod = await db.PaymentMethods.AsNoTracking().FirstOrDefaultAsync(p => p.Code == paymentCode && p.IsActive);
        if (paymentMethod is null) return BadRequest(new { message = "Invalid or inactive payment method." });

        var carrierCode = NormalizeCode(req.ShippingCarrierCode ?? "GHN");
        var shippingQuote = await ResolveShippingFeeAsync(req.Province, carrierCode);
        if (shippingQuote.Carrier is null)
        {
            return BadRequest(new { message = "Invalid or inactive shipping carrier." });
        }

        var shipping = shippingQuote.Fee;
        var grand = subtotal - discount + shipping;

        // Find or create customer (by email)
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Email == req.Email);
        if (customer == null)
        {
            customer = new Customer
            {
                Email = req.Email.Trim(),
                Phone = req.Phone?.Trim(),
                FullName = req.FullName.Trim()
            };
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
        }

        // Create order
        var order = new Order
        {
            OrderNumber = GenerateOrderNumber(),
            CustomerId = customer.CustomerId,
            Email = req.Email.Trim(),
            Phone = req.Phone?.Trim(),
            ShipToName = req.FullName.Trim(),
            ShipToAddress = req.Address.Trim(),
            ShipToProvince = req.Province,
            ShipToDistrict = req.District,
            ShipToWard = req.Ward,
            Subtotal = subtotal,
            DiscountTotal = discount,
            ShippingFee = shipping,
            TaxTotal = 0,
            GrandTotal = grand,
            Status = "Pending",
            PaymentStatus = "Pending",
            PaymentMethodCode = paymentMethod.Code,
            VoucherCode = string.IsNullOrWhiteSpace(req.VoucherCode) ? null : req.VoucherCode?.Trim(),
            ShippingCarrierCode = shippingQuote.Carrier.Code,
            ShippingZoneId = shippingQuote.Zone?.Id
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        foreach (var oi in orderItems)
        {
            oi.OrderId = order.OrderId;
            db.OrderItems.Add(oi);
        }

        // Update inventory (reduce OnHand)
        foreach (var item in req.Items)
        {
            var inv = await db.Inventory.FirstOrDefaultAsync(i => i.VariantId == item.VariantId && i.WarehouseId == 1);
            if (inv == null)
            {
                inv = new Inventory { WarehouseId = 1, VariantId = item.VariantId, OnHand = 0, Reserved = 0 };
                db.Inventory.Add(inv);
            }
            inv.OnHand -= Math.Max(1, item.Quantity);
            inv.UpdatedAtUtc = DateTime.UtcNow;
        }

        await db.SaveChangesAsync();

        return Ok(new CheckoutResult(order.OrderId, order.OrderNumber, shipping, shippingQuote.Zone?.Id));
    }

    private static string GenerateOrderNumber()
    {
        var ts = DateTime.UtcNow;
        return $"V{ts:yyyyMMddHHmmss}{Random.Shared.Next(100, 999)}";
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
