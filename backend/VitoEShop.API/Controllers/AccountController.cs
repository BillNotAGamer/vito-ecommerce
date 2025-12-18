using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using VitoEShop.API.Extensions;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AccountController(AppDbContext db) : ControllerBase
{
    private string? CurrentEmail => User.FindFirstValue(JwtRegisteredClaimNames.Email) ?? User.FindFirstValue(ClaimTypes.Email);
    private Guid? CurrentUserId => Guid.TryParse(User.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private async Task<string?> ResolveCurrentEmailAsync()
    {
        var email = (CurrentEmail ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(email)) return email;

        if (CurrentUserId is Guid userId)
        {
            return await db.Users.AsNoTracking()
                .Where(u => u.UserId == userId)
                .Select(u => u.Email)
                .FirstOrDefaultAsync();
        }

        return null;
    }

    private async Task<Customer> GetOrCreateCustomerAsync()
    {
        var email = (await ResolveCurrentEmailAsync() ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(email)) throw new InvalidOperationException("No email claim.");

        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Email == email);
        if (customer == null)
        {
            customer = new Customer { Email = email, FullName = User.Identity?.Name ?? email, UserId = CurrentUserId };
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
        }
        else if (CurrentUserId.HasValue && customer.UserId == null)
        {
            customer.UserId = CurrentUserId.Value;
            await db.SaveChangesAsync();
        }
        return customer;
    }

    public record ProfileDto(string Email, string FullName, string? Phone, string? CustomerTier);

    [Authorize]
    [HttpGet("profile")]
    public async Task<ActionResult<ProfileDto>> GetProfile()
    {
        var email = await ResolveCurrentEmailAsync();
        if (string.IsNullOrWhiteSpace(email)) return Unauthorized();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email);
        if (user == null) return NotFound();
        var tier = await (from c in db.Customers.AsNoTracking()
                          where c.Email == email
                          join t in db.CustomerTiers.AsNoTracking() on c.CustomerId equals t.CustomerId into tiers
                          from t in tiers.DefaultIfEmpty()
                          select t.TierCode).FirstOrDefaultAsync();
        return Ok(new ProfileDto(user.Email, user.FullName, user.Phone, tier));
    }

    public record UpdateProfileDto(string FullName, string? Phone);

    [Authorize]
    [HttpPut("profile")]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileDto dto)
    {
        var email = await ResolveCurrentEmailAsync();
        if (string.IsNullOrWhiteSpace(email)) return Unauthorized();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user == null) return NotFound();
        user.FullName = dto.FullName?.Trim() ?? user.FullName;
        user.Phone = string.IsNullOrWhiteSpace(dto.Phone) ? null : dto.Phone.Trim();
        await db.SaveChangesAsync();

        // sync to customer if exists
        var cust = await db.Customers.FirstOrDefaultAsync(c => c.Email == email);
        if (cust != null)
        {
            cust.FullName = user.FullName;
            cust.Phone = user.Phone;
            await db.SaveChangesAsync();
        }
        return NoContent();
    }

    public record ChangePasswordDto(string CurrentPassword, string NewPassword);

    [Authorize]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordDto dto)
    {
        var email = await ResolveCurrentEmailAsync();
        if (string.IsNullOrWhiteSpace(email)) return Unauthorized();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user == null) return NotFound();

        var currHash = Hash(dto.CurrentPassword ?? string.Empty);
        if (!currHash.SequenceEqual(user.PasswordHash ?? Array.Empty<byte>()))
            return BadRequest(new { message = "Current password is incorrect" });

        user.PasswordHash = Hash(dto.NewPassword ?? string.Empty);
        await db.SaveChangesAsync();
        return NoContent();
    }

    private static byte[] Hash(string s)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(Encoding.UTF8.GetBytes(s));
    }

    public record AddressDto(long AddressId, string? Label, string Recipient, string Phone, string CountryCode, int? ProvinceId, string? District, string? Ward, string Street, bool IsDefault);
    public record UpsertAddressDto(string? Label, string Recipient, string Phone, string CountryCode, int? ProvinceId, string? District, string? Ward, string Street, bool IsDefault);

    [Authorize]
    [HttpGet("addresses")]
    public async Task<ActionResult<IEnumerable<AddressDto>>> Addresses()
    {
        var cust = await GetOrCreateCustomerAsync();
        var items = await db.CustomerAddresses.AsNoTracking().Where(a => a.CustomerId == cust.CustomerId)
            .OrderByDescending(a => a.IsDefault).ThenByDescending(a => a.CreatedAtUtc)
            .Select(a => new AddressDto(a.AddressId, a.Label, a.Recipient, a.Phone, a.CountryCode, a.ProvinceId, a.District, a.Ward, a.Street, a.IsDefault))
            .ToListAsync();
        return Ok(items);
    }

    [Authorize]
    [HttpPost("addresses")]
    public async Task<ActionResult<AddressDto>> CreateAddress([FromBody] UpsertAddressDto dto)
    {
        var cust = await GetOrCreateCustomerAsync();
        if (dto.IsDefault)
        {
            var existing = await db.CustomerAddresses.Where(a => a.CustomerId == cust.CustomerId && a.IsDefault).ToListAsync();
            foreach (var e in existing) e.IsDefault = false;
        }
        var addr = new CustomerAddress
        {
            CustomerId = cust.CustomerId,
            Label = dto.Label,
            Recipient = dto.Recipient,
            Phone = dto.Phone,
            CountryCode = dto.CountryCode ?? "VN",
            ProvinceId = dto.ProvinceId,
            District = dto.District,
            Ward = dto.Ward,
            Street = dto.Street,
            IsDefault = dto.IsDefault
        };
        db.CustomerAddresses.Add(addr);
        await db.SaveChangesAsync();
        return Ok(new AddressDto(addr.AddressId, addr.Label, addr.Recipient, addr.Phone, addr.CountryCode, addr.ProvinceId, addr.District, addr.Ward, addr.Street, addr.IsDefault));
    }

    [Authorize]
    [HttpPut("addresses/{id:long}")]
    public async Task<IActionResult> UpdateAddress([FromRoute] long id, [FromBody] UpsertAddressDto dto)
    {
        var cust = await GetOrCreateCustomerAsync();
        var addr = await db.CustomerAddresses.FirstOrDefaultAsync(a => a.AddressId == id && a.CustomerId == cust.CustomerId);
        if (addr == null) return NotFound();
        if (dto.IsDefault)
        {
            var existing = await db.CustomerAddresses.Where(a => a.CustomerId == cust.CustomerId && a.IsDefault && a.AddressId != id).ToListAsync();
            foreach (var e in existing) e.IsDefault = false;
        }
        addr.Label = dto.Label;
        addr.Recipient = dto.Recipient;
        addr.Phone = dto.Phone;
        addr.CountryCode = dto.CountryCode ?? addr.CountryCode;
        addr.ProvinceId = dto.ProvinceId;
        addr.District = dto.District;
        addr.Ward = dto.Ward;
        addr.Street = dto.Street;
        addr.IsDefault = dto.IsDefault;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize]
    [HttpDelete("addresses/{id:long}")]
    public async Task<IActionResult> DeleteAddress([FromRoute] long id)
    {
        var cust = await GetOrCreateCustomerAsync();
        var addr = await db.CustomerAddresses.FirstOrDefaultAsync(a => a.AddressId == id && a.CustomerId == cust.CustomerId);
        if (addr == null) return NotFound();
        db.CustomerAddresses.Remove(addr);
        await db.SaveChangesAsync();
        return NoContent();
    }

    public record OrderSummary(long OrderId, string OrderNumber, DateTime PlacedAtUtc, string Status, decimal GrandTotal);

    [Authorize]
    [HttpGet("orders")]
    public async Task<ActionResult<IEnumerable<OrderSummary>>> MyOrders([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        var cust = await GetOrCreateCustomerAsync();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.Orders.AsNoTracking().Where(o => o.CustomerId == cust.CustomerId)
            .OrderByDescending(o => o.PlacedAtUtc);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(o => new OrderSummary(o.OrderId, o.OrderNumber, o.PlacedAtUtc, o.Status, o.GrandTotal))
            .ToListAsync();
        return Ok(items);
    }

    public record OrderItemDto(long OrderItemId, string Title, string Sku, string? Size, string? Color, decimal Price, int Quantity, decimal LineTotal);
    public record ReturnItemLineDto(long OrderItemId, string Title, string Sku, string? Size, string? Color, int Quantity);
    public record ReturnSummaryDto(
        long ReturnRequestId,
        long OrderId,
        string OrderNumber,
        string Status,
        string Resolution,
        string ReasonCategory,
        string? ReasonDetails,
        DateTime RequestedAtUtc,
        DateTime? ProcessedAtUtc,
        DateTime? CompletedAtUtc,
        DateTime? CancelledAtUtc,
        string? AdminNotes,
        List<ReturnItemLineDto> Items);
    public record OrderDetailDto(
        long OrderId,
        string OrderNumber,
        DateTime PlacedAtUtc,
        DateTime? DeliveredAtUtc,
        string Status,
        string PaymentStatus,
        string PaymentMethodCode,
        string ShipToName,
        string ShipToAddress,
        string? ShipToProvince,
        string? ShipToDistrict,
        string? ShipToWard,
        string? Phone,
        decimal Subtotal,
        decimal DiscountTotal,
        decimal ShippingFee,
        decimal TaxTotal,
        decimal GrandTotal,
        string? VoucherCode,
        string? ShippingCarrierCode,
        int? ShippingZoneId,
        string? TrackingNumber,
        bool CanRequestReturn,
        List<OrderItemDto> Items,
        List<ReturnSummaryDto> Returns
    );
    public record CreateReturnItemDto(long OrderItemId, int Quantity);
    public record CreateReturnRequestDto(long OrderId, string Resolution, string ReasonCategory, string? ReasonDetails, List<CreateReturnItemDto> Items);

    [Authorize]
    [HttpGet("orders/{id:long}")]
    public async Task<ActionResult<OrderDetailDto>> OrderDetail([FromRoute] long id)
    {
        var cust = await GetOrCreateCustomerAsync();
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.OrderId == id && o.CustomerId == cust.CustomerId);
        if (order is null) return NotFound();
        var items = await db.OrderItems.AsNoTracking()
            .Where(i => i.OrderId == order.OrderId)
            .Select(i => new OrderItemDto(i.OrderItemId, i.Title, i.Sku, i.Size, i.Color, i.Price, i.Quantity, i.LineTotal))
            .ToListAsync();
        var returnRequests = await db.ReturnRequests.AsNoTracking()
            .Where(r => r.OrderId == order.OrderId)
            .Include(r => r.Items)
                .ThenInclude(i => i.OrderItem)
            .OrderByDescending(r => r.RequestedAtUtc)
            .ToListAsync();
        var returns = returnRequests.Select(r => ToReturnSummaryDto(r, order.OrderNumber)).ToList();
        var canRequestReturn = CanRequestReturn(order);
        var dto = new OrderDetailDto(
            order.OrderId,
            order.OrderNumber,
            order.PlacedAtUtc,
            order.DeliveredAtUtc,
            order.Status,
            order.PaymentStatus,
            order.PaymentMethodCode,
            order.ShipToName,
            order.ShipToAddress,
            order.ShipToProvince,
            order.ShipToDistrict,
            order.ShipToWard,
            order.Phone,
            order.Subtotal,
            order.DiscountTotal,
            order.ShippingFee,
            order.TaxTotal,
            order.GrandTotal,
            order.VoucherCode,
            order.ShippingCarrierCode,
            order.ShippingZoneId,
            order.TrackingNumber,
            canRequestReturn,
            items,
            returns
        );
        return Ok(dto);
    }

    [Authorize]
    [HttpGet("returns")]
    public async Task<ActionResult<IEnumerable<ReturnSummaryDto>>> MyReturns()
    {
        var cust = await GetOrCreateCustomerAsync();
        var requests = await db.ReturnRequests.AsNoTracking()
            .Where(r => r.CustomerId == cust.CustomerId)
            .Include(r => r.Order)
            .Include(r => r.Items)
                .ThenInclude(i => i.OrderItem)
            .OrderByDescending(r => r.RequestedAtUtc)
            .ToListAsync();
        var dtos = requests
            .Select(r => ToReturnSummaryDto(r, r.Order?.OrderNumber ?? $"Order #{r.OrderId}"))
            .ToList();
        return Ok(dtos);
    }

    [Authorize]
    [HttpGet("returns/{id:long}")]
    public async Task<ActionResult<ReturnSummaryDto>> GetReturn([FromRoute] long id)
    {
        var cust = await GetOrCreateCustomerAsync();
        var request = await db.ReturnRequests.AsNoTracking()
            .Where(r => r.ReturnRequestId == id && r.CustomerId == cust.CustomerId)
            .Include(r => r.Order)
            .Include(r => r.Items)
                .ThenInclude(i => i.OrderItem)
            .FirstOrDefaultAsync();
        if (request is null) return NotFound();
        return Ok(ToReturnSummaryDto(request, request.Order?.OrderNumber ?? $"Order #{request.OrderId}"));
    }

    [Authorize]
    [HttpPost("returns")]
    public async Task<ActionResult<ReturnSummaryDto>> CreateReturn([FromBody] CreateReturnRequestDto dto)
    {
        if (dto.Items is null || dto.Items.Count == 0)
            return BadRequest(new { message = "Select at least one item to return." });

        var cust = await GetOrCreateCustomerAsync();
        var order = await db.Orders.FirstOrDefaultAsync(o => o.OrderId == dto.OrderId && o.CustomerId == cust.CustomerId);
        if (order is null) return NotFound(new { message = "Order not found." });

        if (!CanRequestReturn(order))
        {
            return BadRequest(new { message = "This order is no longer eligible for return." });
        }

        var orderItems = await db.OrderItems.Where(i => i.OrderId == order.OrderId).ToDictionaryAsync(i => i.OrderItemId);
        var groupedItems = dto.Items
            .GroupBy(i => i.OrderItemId)
            .Select(g => new { OrderItemId = g.Key, Quantity = g.Sum(x => Math.Max(0, x.Quantity)) })
            .Where(x => x.Quantity > 0)
            .ToList();
        if (groupedItems.Count == 0)
            return BadRequest(new { message = "Invalid item quantities." });

        foreach (var item in groupedItems)
        {
            if (!orderItems.TryGetValue(item.OrderItemId, out _))
            {
                return BadRequest(new { message = "One or more items do not belong to this order." });
            }
        }

        var activeReturnQuantities = await db.ReturnItems
            .Where(ri => ri.ReturnRequest.OrderId == order.OrderId &&
                         ri.ReturnRequest.Status != "Rejected" &&
                         ri.ReturnRequest.Status != "Cancelled")
            .GroupBy(ri => ri.OrderItemId)
            .Select(g => new { g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Quantity);

        foreach (var item in groupedItems)
        {
            var orderItem = orderItems[item.OrderItemId];
            var alreadyRequested = activeReturnQuantities.TryGetValue(item.OrderItemId, out var qty) ? qty : 0;
            var remaining = orderItem.Quantity - alreadyRequested;
            if (item.Quantity > remaining)
            {
                return BadRequest(new { message = $"Only {remaining} unit(s) of {orderItem.Sku} remain eligible for return." });
            }
        }

        var reasonCategory = (dto.ReasonCategory ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reasonCategory))
            return BadRequest(new { message = "Reason category is required." });

        var request = new ReturnRequest
        {
            OrderId = order.OrderId,
            CustomerId = cust.CustomerId,
            Resolution = NormalizeResolution(dto.Resolution),
            ReasonCategory = reasonCategory,
            ReasonDetails = string.IsNullOrWhiteSpace(dto.ReasonDetails) ? null : dto.ReasonDetails.Trim(),
            Status = "Requested"
        };

        foreach (var item in groupedItems)
        {
            request.Items.Add(new ReturnItem
            {
                OrderItemId = item.OrderItemId,
                Quantity = item.Quantity
            });
        }

        db.ReturnRequests.Add(request);
        await db.SaveChangesAsync();

        var created = await db.ReturnRequests.AsNoTracking()
            .Where(r => r.ReturnRequestId == request.ReturnRequestId)
            .Include(r => r.Items)
                .ThenInclude(i => i.OrderItem)
            .FirstAsync();

        var dtoResult = ToReturnSummaryDto(created, order.OrderNumber);
        return CreatedAtAction(nameof(GetReturn), new { id = created.ReturnRequestId }, dtoResult);
    }

    [Authorize]
    [HttpPost("returns/{id:long}/cancel")]
    public async Task<IActionResult> CancelReturn([FromRoute] long id)
    {
        var cust = await GetOrCreateCustomerAsync();
        var request = await db.ReturnRequests.FirstOrDefaultAsync(r => r.ReturnRequestId == id && r.CustomerId == cust.CustomerId);
        if (request is null) return NotFound();
        if (!request.Status.Equals("Requested", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Only pending requests can be cancelled." });
        }
        request.Status = "Cancelled";
        request.CancelledAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return NoContent();
    }

    // Wishlist
    public record WishlistItemDto(long ProductId, string Title, string Slug, string? Brand, decimal? MinPrice, decimal? MaxPrice, string? ImageUrl);

    [Authorize]
    [HttpGet("wishlist")]
    public async Task<ActionResult<IEnumerable<WishlistItemDto>>> Wishlist()
    {
        var cust = await GetOrCreateCustomerAsync();
        var productIds = await db.Wishlists.AsNoTracking().Where(w => w.CustomerId == cust.CustomerId).Select(w => w.ProductId).ToListAsync();
        if (productIds.Count == 0) return Ok(Array.Empty<WishlistItemDto>());

        var prods = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.ProductId)).ToListAsync();
        var ids = prods.Select(p => p.ProductId).ToList();
        var priceRanges = await db.ProductVariants.AsNoTracking()
            .Where(v => v.IsActive && ids.Contains(v.ProductId))
            .GroupBy(v => v.ProductId)
            .Select(g => new { ProductId = g.Key, MinPrice = g.Min(x => (decimal?)x.Price), MaxPrice = g.Max(x => (decimal?)x.Price) })
            .ToDictionaryAsync(x => x.ProductId);
        var rawImages = await db.ProductImages.AsNoTracking()
            .Where(i => ids.Contains(i.ProductId))
            .OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder)
            .GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Url = g.First().Url })
            .ToListAsync();
        var imageByProduct = rawImages.ToDictionary(
            x => x.ProductId,
            x => ImageUrlHelper.ResolveImageUrl(Request, x.Url));

        var list = prods.Select(p => new WishlistItemDto(
            p.ProductId,
            p.Title,
            p.Slug,
            p.Brand,
            priceRanges.TryGetValue(p.ProductId, out var pr) ? pr.MinPrice : null,
            priceRanges.TryGetValue(p.ProductId, out pr) ? pr.MaxPrice : null,
            imageByProduct.TryGetValue(p.ProductId, out var u) ? u : null
        )).ToList();
        return Ok(list);
    }

    [Authorize]
    [HttpPost("wishlist/{productId:long}")]
    public async Task<IActionResult> AddWishlist([FromRoute] long productId)
    {
        var cust = await GetOrCreateCustomerAsync();
        var exists = await db.Wishlists.AnyAsync(w => w.CustomerId == cust.CustomerId && w.ProductId == productId);
        if (!exists)
        {
            db.Wishlists.Add(new Wishlist { CustomerId = cust.CustomerId, ProductId = productId });
            await db.SaveChangesAsync();
        }
        return NoContent();
    }

    [Authorize]
    [HttpDelete("wishlist/{productId:long}")]
    public async Task<IActionResult> RemoveWishlist([FromRoute] long productId)
    {
        var cust = await GetOrCreateCustomerAsync();
        var item = await db.Wishlists.FirstOrDefaultAsync(w => w.CustomerId == cust.CustomerId && w.ProductId == productId);
        if (item != null)
        {
            db.Wishlists.Remove(item);
            await db.SaveChangesAsync();
        }
        return NoContent();
    }

    private static bool CanRequestReturn(Order order)
    {
        if (string.IsNullOrWhiteSpace(order.Status)) return false;
        if (!order.Status.Equals("Delivered", StringComparison.OrdinalIgnoreCase) &&
            !order.Status.Equals("Shipped", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var deliveredAt = order.DeliveredAtUtc ?? order.ShippedAtUtc ?? order.PlacedAtUtc;
        return deliveredAt >= DateTime.UtcNow.AddDays(-14);
    }

    private static ReturnSummaryDto ToReturnSummaryDto(ReturnRequest request, string orderNumber)
    {
        var items = request.Items
            .OrderByDescending(i => i.ReturnItemId)
            .Select(i => new ReturnItemLineDto(
                i.OrderItemId,
                i.OrderItem?.Title ?? "Item",
                i.OrderItem?.Sku ?? string.Empty,
                i.OrderItem?.Size,
                i.OrderItem?.Color,
                i.Quantity))
            .ToList();

        return new ReturnSummaryDto(
            request.ReturnRequestId,
            request.OrderId,
            orderNumber,
            request.Status,
            request.Resolution,
            request.ReasonCategory,
            request.ReasonDetails,
            request.RequestedAtUtc,
            request.ProcessedAtUtc,
            request.CompletedAtUtc,
            request.CancelledAtUtc,
            request.AdminNotes,
            items
        );
    }

    private static string NormalizeResolution(string? resolution)
    {
        var value = (resolution ?? "Refund").Trim().ToLowerInvariant();
        return value == "exchange" ? "Exchange" : "Refund";
    }
}
