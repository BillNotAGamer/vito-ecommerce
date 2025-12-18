using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Data
{
    // Lớp "vỏ" gom tất cả config + seed
    public static class EfConfigurations
    {
        // 1) SEED THAM CHIẾU
        public static class SeedRefs
        {
            public static void Seed(ModelBuilder mb)
            {
                mb.Entity<OrderStatusRef>().HasData(
                    new OrderStatusRef { StatusCode = "Pending", SortOrder = 0 },
                    new OrderStatusRef { StatusCode = "Confirmed", SortOrder = 1 },
                    new OrderStatusRef { StatusCode = "Shipped", SortOrder = 2 },
                    new OrderStatusRef { StatusCode = "Delivered", SortOrder = 3 },
                    new OrderStatusRef { StatusCode = "Cancelled", SortOrder = 9 }
                );
                mb.Entity<PaymentStatusRef>().HasData(
                    new PaymentStatusRef { StatusCode = "Pending", SortOrder = 0 },
                    new PaymentStatusRef { StatusCode = "Authorized", SortOrder = 1 },
                    new PaymentStatusRef { StatusCode = "Paid", SortOrder = 2 },
                    new PaymentStatusRef { StatusCode = "Failed", SortOrder = 9 },
                    new PaymentStatusRef { StatusCode = "Refunded", SortOrder = 10 }
                );
                mb.Entity<PaymentMethod>().HasData(
                    new PaymentMethod { Id = 1, Name = "Cash on Delivery", Code = "COD", Description = "Thanh toán khi nhận hàng", IsActive = true },
                    new PaymentMethod { Id = 2, Name = "VNPay", Code = "VNPAY", Description = "VNPay gateway", IsActive = true },
                    new PaymentMethod { Id = 3, Name = "MoMo", Code = "MOMO", Description = "MoMo e-wallet", IsActive = true },
                    new PaymentMethod { Id = 4, Name = "Bank Card", Code = "CARD", Description = "Thẻ ngân hàng", IsActive = false }
                );
                mb.Entity<ShippingCarrier>().HasData(
                    new ShippingCarrier { Id = 1, Name = "Giao Hàng Nhanh", Code = "GHN", IsActive = true },
                    new ShippingCarrier { Id = 2, Name = "Giao Hàng Tiết Kiệm", Code = "GHTK", IsActive = true },
                    new ShippingCarrier { Id = 3, Name = "VNPost", Code = "VNPOST", IsActive = true }
                );
                mb.Entity<ShippingZone>().HasData(
                    new ShippingZone { Id = 1, Name = "Nationwide", Provinces = "*" }
                );
                mb.Entity<ShippingFeeRule>().HasData(
                    new ShippingFeeRule { Id = 1, ZoneId = 1, CarrierId = 1, BaseFee = 30000, Note = "Standard GHN fee" },
                    new ShippingFeeRule { Id = 2, ZoneId = 1, CarrierId = 2, BaseFee = 28000, Note = "Standard GHTK fee" },
                    new ShippingFeeRule { Id = 3, ZoneId = 1, CarrierId = 3, BaseFee = 25000, Note = "Standard VNPost fee" }
                );
                mb.Entity<Role>().HasData(
                    new Role { RoleId = 1, Name = "Admin" },
                    new Role { RoleId = 2, Name = "CatalogManager" },
                    new Role { RoleId = 3, Name = "Support" }
                );
                mb.Entity<MemberTierRef>().HasData(
                    new MemberTierRef { TierCode = "Bronze", Name = "Đồng", MinOrders = 0, MaxOrders = 2 },
                    new MemberTierRef { TierCode = "Silver", Name = "Bạc", MinOrders = 3, MaxOrders = 9 },
                    new MemberTierRef { TierCode = "Gold", Name = "Vàng", MinOrders = 10, MaxOrders = 24 },
                    new MemberTierRef { TierCode = "Platinum", Name = "Bạch kim", MinOrders = 25, MaxOrders = null }
                );
                mb.Entity<Warehouse>().HasData(new Warehouse { WarehouseId = 1, Name = "Kho chính", IsActive = true });
            }
        }

        // 2) TẤT CẢ CÁC CẤU HÌNH (đều để public để ApplyConfigurationsFromAssembly có thể quét)
        public class UserCfg : IEntityTypeConfiguration<User>
        {
            public void Configure(EntityTypeBuilder<User> b)
            {
                b.HasKey(x => x.UserId);
                b.HasIndex(x => x.Email).IsUnique();
            }
        }
        public class PasswordResetTokenCfg : IEntityTypeConfiguration<PasswordResetToken>
        {
            public void Configure(EntityTypeBuilder<PasswordResetToken> b)
            {
                b.HasKey(x => x.Id);
                b.Property(x => x.Token).HasMaxLength(256).IsRequired();
                b.HasIndex(x => x.Token).IsUnique();
                b.HasIndex(x => new { x.UserId, x.ExpiresAtUtc });
                b.HasOne(x => x.User)
                    .WithMany()
                    .HasForeignKey(x => x.UserId)
                    .OnDelete(DeleteBehavior.Cascade);
            }
        }
        public class RoleCfg : IEntityTypeConfiguration<Role>
        {
            public void Configure(EntityTypeBuilder<Role> b)
            {
                b.HasKey(x => x.RoleId);
                b.HasIndex(x => x.Name).IsUnique();
            }
        }
        public class UserRoleCfg : IEntityTypeConfiguration<UserRole>
        {
            public void Configure(EntityTypeBuilder<UserRole> b)
            {
                b.HasKey(x => new { x.UserId, x.RoleId });
                b.HasOne(x => x.User).WithMany(x => x.UserRoles).HasForeignKey(x => x.UserId);
                b.HasOne(x => x.Role).WithMany(x => x.UserRoles).HasForeignKey(x => x.RoleId);
            }
        }
        public class CustomerCfg : IEntityTypeConfiguration<Customer>
        {
            public void Configure(EntityTypeBuilder<Customer> b)
            {
                b.HasKey(x => x.CustomerId);
                b.HasIndex(x => x.Email).IsUnique();
            }
        }
        public class CustomerAddressCfg : IEntityTypeConfiguration<CustomerAddress>
        {
            public void Configure(EntityTypeBuilder<CustomerAddress> b)
            {
                b.HasKey(x => x.AddressId);
                b.HasIndex(x => new { x.CustomerId, x.IsDefault });
            }
        }
        public class CategoryCfg : IEntityTypeConfiguration<Category>
        {
            public void Configure(EntityTypeBuilder<Category> b)
            {
                b.HasKey(x => x.CategoryId);
                b.HasIndex(x => x.Slug).IsUnique();
                b.HasOne<Category>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.NoAction);
            }
        }
        public class ProductCfg : IEntityTypeConfiguration<Product>
        {
            public void Configure(EntityTypeBuilder<Product> b)
            {
                b.HasKey(x => x.ProductId);
                b.HasIndex(x => x.Slug).IsUnique();
                b.HasIndex(x => x.Status);
                b.Property(x => x.Title).HasMaxLength(256).IsRequired();
            }
        }
        public class ProductVariantCfg : IEntityTypeConfiguration<ProductVariant>
        {
            public void Configure(EntityTypeBuilder<ProductVariant> b)
            {
                b.HasKey(x => x.VariantId);
                b.HasIndex(x => new { x.ProductId, x.IsActive });
                b.HasIndex(x => x.Sku).IsUnique();
            }
        }
        public class ProductImageCfg : IEntityTypeConfiguration<ProductImage>
        {
            public void Configure(EntityTypeBuilder<ProductImage> b)
            {
                b.HasKey(x => x.ImageId);
                b.HasIndex(x => new { x.ProductId, x.IsPrimary, x.SortOrder });
            }
        }
        public class VariantImageCfg : IEntityTypeConfiguration<VariantImage>
        {
            public void Configure(EntityTypeBuilder<VariantImage> b)
            {
                b.HasKey(x => x.Id);
                b.HasIndex(x => new { x.VariantId, x.SortOrder });
            }
        }

        public class ProductCategoryCfg : IEntityTypeConfiguration<ProductCategory>
        {
            public void Configure(EntityTypeBuilder<ProductCategory> b)
            {
                b.HasKey(x => new { x.ProductId, x.CategoryId });
                b.HasIndex(x => x.CategoryId);
            }
        }


        public class WarehouseCfg : IEntityTypeConfiguration<Warehouse>
        {
            public void Configure(EntityTypeBuilder<Warehouse> b) => b.HasKey(x => x.WarehouseId);
        }
        public class InventoryCfg : IEntityTypeConfiguration<Inventory>
        {
            public void Configure(EntityTypeBuilder<Inventory> b)
            {
                b.HasKey(x => new { x.WarehouseId, x.VariantId });
                b.HasCheckConstraint("CK_Inventory_NonNegative", "[OnHand] >= 0 AND [Reserved] >= 0");
                b.HasIndex(x => x.VariantId);
            }
        }

        public class OrderStatusRefCfg : IEntityTypeConfiguration<OrderStatusRef>
        {
            public void Configure(EntityTypeBuilder<OrderStatusRef> b) => b.HasKey(x => x.StatusCode);
        }
        public class PaymentStatusRefCfg : IEntityTypeConfiguration<PaymentStatusRef>
        {
            public void Configure(EntityTypeBuilder<PaymentStatusRef> b) => b.HasKey(x => x.StatusCode);
        }
        public class PaymentMethodCfg : IEntityTypeConfiguration<PaymentMethod>
        {
            public void Configure(EntityTypeBuilder<PaymentMethod> b)
            {
                b.ToTable("PaymentMethodConfigs");
                b.HasKey(x => x.Id);
                b.HasIndex(x => x.Code).IsUnique();
                b.Property(x => x.Name).HasMaxLength(128).IsRequired();
                b.Property(x => x.Code).HasMaxLength(64).IsRequired();
                b.Property(x => x.Description).HasMaxLength(512);
            }
        }
        public class ShippingCarrierCfg : IEntityTypeConfiguration<ShippingCarrier>
        {
            public void Configure(EntityTypeBuilder<ShippingCarrier> b)
            {
                b.ToTable("ShippingCarriers");
                b.HasKey(x => x.Id);
                b.HasIndex(x => x.Code).IsUnique();
                b.Property(x => x.Name).HasMaxLength(128).IsRequired();
                b.Property(x => x.Code).HasMaxLength(64).IsRequired();
            }
        }
        public class ShippingZoneCfg : IEntityTypeConfiguration<ShippingZone>
        {
            public void Configure(EntityTypeBuilder<ShippingZone> b)
            {
                b.ToTable("ShippingZones");
                b.HasKey(x => x.Id);
                b.Property(x => x.Name).HasMaxLength(128).IsRequired();
                b.Property(x => x.Provinces).HasMaxLength(4000).IsRequired();
            }
        }
        public class ShippingFeeRuleCfg : IEntityTypeConfiguration<ShippingFeeRule>
        {
            public void Configure(EntityTypeBuilder<ShippingFeeRule> b)
            {
                b.ToTable("ShippingFeeRules");
                b.HasKey(x => x.Id);
                b.HasIndex(x => new { x.ZoneId, x.CarrierId }).IsUnique();
                b.Property(x => x.BaseFee).HasColumnType("decimal(18,2)");
                b.Property(x => x.Note).HasMaxLength(512);
                b.HasOne<ShippingZone>().WithMany().HasForeignKey(x => x.ZoneId).OnDelete(DeleteBehavior.Cascade);
                b.HasOne<ShippingCarrier>().WithMany().HasForeignKey(x => x.CarrierId).OnDelete(DeleteBehavior.Restrict);
            }
        }

        public class OrderCfg : IEntityTypeConfiguration<Order>
        {
            public void Configure(EntityTypeBuilder<Order> b)
            {
                b.HasKey(x => x.OrderId);
                b.HasIndex(x => x.OrderNumber).IsUnique();
                b.HasIndex(x => new { x.CustomerId, x.PlacedAtUtc });
                b.HasIndex(x => new { x.Status, x.PlacedAtUtc });
                b.HasIndex(x => x.PaymentMethodCode);
                b.HasIndex(x => x.ShippingCarrierCode);
                b.HasIndex(x => x.ShippingZoneId);
                b.HasIndex(x => x.TrackingNumber);

                b.HasOne<OrderStatusRef>().WithMany().HasForeignKey(x => x.Status).OnDelete(DeleteBehavior.NoAction);
                b.HasOne<PaymentStatusRef>().WithMany().HasForeignKey(x => x.PaymentStatus).OnDelete(DeleteBehavior.NoAction);
                b.HasOne<PaymentMethod>().WithMany()
                    .HasPrincipalKey(x => x.Code)
                    .HasForeignKey(x => x.PaymentMethodCode)
                    .OnDelete(DeleteBehavior.NoAction);
                b.HasOne<ShippingCarrier>().WithMany()
                    .HasPrincipalKey(x => x.Code)
                    .HasForeignKey(x => x.ShippingCarrierCode)
                    .OnDelete(DeleteBehavior.NoAction);
                b.HasOne<ShippingZone>().WithMany()
                    .HasForeignKey(x => x.ShippingZoneId)
                    .OnDelete(DeleteBehavior.SetNull);
            }
        }
        public class OrderItemCfg : IEntityTypeConfiguration<OrderItem>
        {
            public void Configure(EntityTypeBuilder<OrderItem> b)
            {
                b.HasKey(x => x.OrderItemId);
                b.HasIndex(x => x.OrderId);
            }
        }
        public class ShipmentCfg : IEntityTypeConfiguration<Shipment>
        {
            public void Configure(EntityTypeBuilder<Shipment> b)
            {
                b.HasKey(x => x.ShipmentId);
                b.HasIndex(x => new { x.ShippingCarrierCode, x.TrackingNumber }).IsUnique();
                b.HasOne<ShippingCarrier>().WithMany()
                    .HasPrincipalKey(x => x.Code)
                    .HasForeignKey(x => x.ShippingCarrierCode)
                    .OnDelete(DeleteBehavior.NoAction);
            }
        }

        public class PromotionCfg : IEntityTypeConfiguration<Promotion>
        {
            public void Configure(EntityTypeBuilder<Promotion> b)
            {
                b.HasKey(x => x.PromotionId);
                b.HasIndex(x => x.IsActive);
            }
        }
        public class PromotionProductCfg : IEntityTypeConfiguration<PromotionProduct>
        {
            public void Configure(EntityTypeBuilder<PromotionProduct> b)
            {
                b.HasKey(x => new { x.PromotionId, x.ProductId, x.VariantId });
            }
        }
        public class VoucherCfg : IEntityTypeConfiguration<Voucher>
        {
            public void Configure(EntityTypeBuilder<Voucher> b)
            {
                b.HasKey(x => x.VoucherCode);
                b.HasIndex(x => x.IsActive);
            }
        }
        public class VoucherRedemptionCfg : IEntityTypeConfiguration<VoucherRedemption>
        {
            public void Configure(EntityTypeBuilder<VoucherRedemption> b)
            {
                b.HasKey(x => x.Id);
                b.HasIndex(x => x.VoucherCode);
                b.HasIndex(x => x.CustomerId);
            }
        }

        public class WishlistCfg : IEntityTypeConfiguration<Wishlist>
        {
            public void Configure(EntityTypeBuilder<Wishlist> b)
            {
                b.HasKey(x => new { x.CustomerId, x.ProductId });
            }
        }
        public class ProductReviewCfg : IEntityTypeConfiguration<ProductReview>
        {
            public void Configure(EntityTypeBuilder<ProductReview> b)
            {
                b.HasKey(x => x.ReviewId);
                b.HasIndex(x => new { x.ProductId, x.IsApproved });
            }
        }
        public class MemberTierRefCfg : IEntityTypeConfiguration<MemberTierRef>
        {
            public void Configure(EntityTypeBuilder<MemberTierRef> b) => b.HasKey(x => x.TierCode);
        }
        public class CustomerTierCfg : IEntityTypeConfiguration<CustomerTier>
        {
            public void Configure(EntityTypeBuilder<CustomerTier> b) => b.HasKey(x => x.CustomerId);
        }
        public class AdminActivityLogCfg : IEntityTypeConfiguration<AdminActivityLog>
        {
            public void Configure(EntityTypeBuilder<AdminActivityLog> b)
            {
                b.HasKey(x => x.LogId);
                b.HasIndex(x => new { x.ActorUserId, x.CreatedAtUtc });
            }
        }

        public class ReturnRequestCfg : IEntityTypeConfiguration<ReturnRequest>
        {
            public void Configure(EntityTypeBuilder<ReturnRequest> b)
            {
                b.HasKey(x => x.ReturnRequestId);
                b.HasIndex(x => new { x.OrderId, x.Status });
                b.Property(x => x.Status).HasMaxLength(32);
                b.Property(x => x.Resolution).HasMaxLength(32);
                b.Property(x => x.ReasonCategory).HasMaxLength(128);
                b.Property(x => x.AdminNotes).HasMaxLength(1024);
                b.HasOne(x => x.Order)
                    .WithMany()
                    .HasForeignKey(x => x.OrderId)
                    .OnDelete(DeleteBehavior.Cascade);
                b.HasOne(x => x.Customer)
                    .WithMany()
                    .HasForeignKey(x => x.CustomerId)
                    .OnDelete(DeleteBehavior.Cascade);
                b.HasMany(x => x.Items)
                    .WithOne(i => i.ReturnRequest)
                    .HasForeignKey(i => i.ReturnRequestId)
                    .OnDelete(DeleteBehavior.Cascade);
            }
        }

        public class ReturnItemCfg : IEntityTypeConfiguration<ReturnItem>
        {
            public void Configure(EntityTypeBuilder<ReturnItem> b)
            {
                b.HasKey(x => x.ReturnItemId);
                b.HasIndex(x => x.OrderItemId);
                b.HasOne(x => x.OrderItem)
                    .WithMany()
                    .HasForeignKey(x => x.OrderItemId)
                    .OnDelete(DeleteBehavior.NoAction);
            }
        }
    }
}


