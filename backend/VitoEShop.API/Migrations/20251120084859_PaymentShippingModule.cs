using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace VitoEShop.API.Migrations
{
    /// <inheritdoc />
    public partial class PaymentShippingModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Orders_Carriers_CarrierCode",
                table: "Orders");

            migrationBuilder.DropForeignKey(
                name: "FK_Orders_PaymentMethods_PaymentMethod",
                table: "Orders");

            migrationBuilder.DropTable(
                name: "Carriers");

            migrationBuilder.DropTable(
                name: "PaymentMethods");

            migrationBuilder.DropIndex(
                name: "IX_Shipments_CarrierCode_TrackingNumber",
                table: "Shipments");

            migrationBuilder.DropIndex(
                name: "IX_Orders_CarrierCode",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_PaymentMethod",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CarrierCode",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "CarrierCode",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PaymentMethod",
                table: "Orders");

            migrationBuilder.AddColumn<string>(
                name: "ShippingCarrierCode",
                table: "Shipments",
                type: "nvarchar(64)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PaymentMethodCode",
                table: "Orders",
                type: "nvarchar(64)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ShippingCarrierCode",
                table: "Orders",
                type: "nvarchar(64)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "ShippingZoneId",
                table: "Orders",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PaymentMethodConfigs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentMethodConfigs", x => x.Id);
                    table.UniqueConstraint("AK_PaymentMethodConfigs_Code", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "ShippingCarriers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShippingCarriers", x => x.Id);
                    table.UniqueConstraint("AK_ShippingCarriers_Code", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "ShippingZones",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Provinces = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShippingZones", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ShippingFeeRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ZoneId = table.Column<int>(type: "int", nullable: false),
                    CarrierId = table.Column<int>(type: "int", nullable: false),
                    BaseFee = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShippingFeeRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShippingFeeRules_ShippingCarriers_CarrierId",
                        column: x => x.CarrierId,
                        principalTable: "ShippingCarriers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShippingFeeRules_ShippingZones_ZoneId",
                        column: x => x.ZoneId,
                        principalTable: "ShippingZones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "PaymentMethodConfigs",
                columns: new[] { "Id", "Code", "Description", "IsActive", "Name" },
                values: new object[,]
                {
                    { 1, "COD", "Thanh toán khi nhận hàng", true, "Cash on Delivery" },
                    { 2, "VNPAY", "VNPay gateway", true, "VNPay" },
                    { 3, "MOMO", "MoMo e-wallet", true, "MoMo" },
                    { 4, "CARD", "Thẻ ngân hàng", false, "Bank Card" }
                });

            migrationBuilder.InsertData(
                table: "ShippingCarriers",
                columns: new[] { "Id", "Code", "IsActive", "Name" },
                values: new object[,]
                {
                    { 1, "GHN", true, "Giao Hàng Nhanh" },
                    { 2, "GHTK", true, "Giao Hàng Tiết Kiệm" },
                    { 3, "VNPOST", true, "VNPost" }
                });

            migrationBuilder.InsertData(
                table: "ShippingZones",
                columns: new[] { "Id", "Name", "Provinces" },
                values: new object[] { 1, "Nationwide", "*" });

            migrationBuilder.InsertData(
                table: "ShippingFeeRules",
                columns: new[] { "Id", "BaseFee", "CarrierId", "Note", "ZoneId" },
                values: new object[,]
                {
                    { 1, 30000m, 1, "Standard GHN fee", 1 },
                    { 2, 28000m, 2, "Standard GHTK fee", 1 },
                    { 3, 25000m, 3, "Standard VNPost fee", 1 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Shipments_ShippingCarrierCode_TrackingNumber",
                table: "Shipments",
                columns: new[] { "ShippingCarrierCode", "TrackingNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_PaymentMethodCode",
                table: "Orders",
                column: "PaymentMethodCode");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_ShippingCarrierCode",
                table: "Orders",
                column: "ShippingCarrierCode");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_ShippingZoneId",
                table: "Orders",
                column: "ShippingZoneId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentMethodConfigs_Code",
                table: "PaymentMethodConfigs",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShippingCarriers_Code",
                table: "ShippingCarriers",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShippingFeeRules_CarrierId",
                table: "ShippingFeeRules",
                column: "CarrierId");

            migrationBuilder.CreateIndex(
                name: "IX_ShippingFeeRules_ZoneId_CarrierId",
                table: "ShippingFeeRules",
                columns: new[] { "ZoneId", "CarrierId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_PaymentMethodConfigs_PaymentMethodCode",
                table: "Orders",
                column: "PaymentMethodCode",
                principalTable: "PaymentMethodConfigs",
                principalColumn: "Code");

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_ShippingCarriers_ShippingCarrierCode",
                table: "Orders",
                column: "ShippingCarrierCode",
                principalTable: "ShippingCarriers",
                principalColumn: "Code");

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_ShippingZones_ShippingZoneId",
                table: "Orders",
                column: "ShippingZoneId",
                principalTable: "ShippingZones",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Shipments_ShippingCarriers_ShippingCarrierCode",
                table: "Shipments",
                column: "ShippingCarrierCode",
                principalTable: "ShippingCarriers",
                principalColumn: "Code");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Orders_PaymentMethodConfigs_PaymentMethodCode",
                table: "Orders");

            migrationBuilder.DropForeignKey(
                name: "FK_Orders_ShippingCarriers_ShippingCarrierCode",
                table: "Orders");

            migrationBuilder.DropForeignKey(
                name: "FK_Orders_ShippingZones_ShippingZoneId",
                table: "Orders");

            migrationBuilder.DropForeignKey(
                name: "FK_Shipments_ShippingCarriers_ShippingCarrierCode",
                table: "Shipments");

            migrationBuilder.DropTable(
                name: "PaymentMethodConfigs");

            migrationBuilder.DropTable(
                name: "ShippingFeeRules");

            migrationBuilder.DropTable(
                name: "ShippingCarriers");

            migrationBuilder.DropTable(
                name: "ShippingZones");

            migrationBuilder.DropIndex(
                name: "IX_Shipments_ShippingCarrierCode_TrackingNumber",
                table: "Shipments");

            migrationBuilder.DropIndex(
                name: "IX_Orders_PaymentMethodCode",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_ShippingCarrierCode",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_ShippingZoneId",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ShippingCarrierCode",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "PaymentMethodCode",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ShippingCarrierCode",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ShippingZoneId",
                table: "Orders");

            migrationBuilder.AddColumn<string>(
                name: "CarrierCode",
                table: "Shipments",
                type: "nvarchar(450)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CarrierCode",
                table: "Orders",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentMethod",
                table: "Orders",
                type: "nvarchar(450)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "Carriers",
                columns: table => new
                {
                    CarrierCode = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Carriers", x => x.CarrierCode);
                });

            migrationBuilder.CreateTable(
                name: "PaymentMethods",
                columns: table => new
                {
                    MethodCode = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentMethods", x => x.MethodCode);
                });

            migrationBuilder.InsertData(
                table: "Carriers",
                columns: new[] { "CarrierCode", "DisplayName" },
                values: new object[,]
                {
                    { "GHN", "Giao Hàng Nhanh" },
                    { "GHTK", "Giao Hàng Tiết Kiệm" },
                    { "VNPOST", "VNPost" }
                });

            migrationBuilder.InsertData(
                table: "PaymentMethods",
                columns: new[] { "MethodCode", "DisplayName" },
                values: new object[,]
                {
                    { "CARD", "Thẻ ngân hàng" },
                    { "COD", "Thanh toán khi nhận hàng" },
                    { "MOMO", "MoMo" },
                    { "VNPAY", "VNPay" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Shipments_CarrierCode_TrackingNumber",
                table: "Shipments",
                columns: new[] { "CarrierCode", "TrackingNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CarrierCode",
                table: "Orders",
                column: "CarrierCode");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_PaymentMethod",
                table: "Orders",
                column: "PaymentMethod");

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_Carriers_CarrierCode",
                table: "Orders",
                column: "CarrierCode",
                principalTable: "Carriers",
                principalColumn: "CarrierCode");

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_PaymentMethods_PaymentMethod",
                table: "Orders",
                column: "PaymentMethod",
                principalTable: "PaymentMethods",
                principalColumn: "MethodCode");
        }
    }
}
