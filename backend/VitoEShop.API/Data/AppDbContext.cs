using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Models;
using static VitoEShop.API.Data.EfConfigurations;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }
    // Core
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();

    // Catalog
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<VariantImage> VariantImages => Set<VariantImage>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Inventory> Inventory => Set<Inventory>();

    // Orders/Payments/Shipping
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderStatusRef> OrderStatuses => Set<OrderStatusRef>();
    public DbSet<PaymentStatusRef> PaymentStatuses => Set<PaymentStatusRef>();
    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();
    public DbSet<ShippingCarrier> ShippingCarriers => Set<ShippingCarrier>();
    public DbSet<ShippingZone> ShippingZones => Set<ShippingZone>();
    public DbSet<ShippingFeeRule> ShippingFeeRules => Set<ShippingFeeRule>();

    // Promotions
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<PromotionProduct> PromotionProducts => Set<PromotionProduct>();
    public DbSet<Voucher> Vouchers => Set<Voucher>();
    public DbSet<VoucherRedemption> VoucherRedemptions => Set<VoucherRedemption>();

    // Social/Loyalty
    public DbSet<Wishlist> Wishlists => Set<Wishlist>();
    public DbSet<ProductReview> ProductReviews => Set<ProductReview>();
    public DbSet<MemberTierRef> MemberTiersRef => Set<MemberTierRef>();
    public DbSet<CustomerTier> CustomerTiers => Set<CustomerTier>();
    public DbSet<ReturnRequest> ReturnRequests => Set<ReturnRequest>();
    public DbSet<ReturnItem> ReturnItems => Set<ReturnItem>();

    // Audit
    public DbSet<AdminActivityLog> AdminActivityLogs => Set<AdminActivityLog>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        // apply configs
        mb.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // seed enum-like refs
        SeedRefs.Seed(mb);
    }
}
