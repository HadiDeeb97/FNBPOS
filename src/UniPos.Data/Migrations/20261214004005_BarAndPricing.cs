using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UniPos.Data.Migrations
{
    /// <inheritdoc />
    public partial class BarAndPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MinimumAge",
                table: "Settings",
                type: "int",
                nullable: false,
                defaultValue: 18);

            migrationBuilder.AddColumn<DateTime>(
                name: "AgeCheckedAt",
                table: "Sales",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AgeCheckedByUserId",
                table: "Sales",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PriceRuleName",
                table: "SaleLines",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RegularPrice",
                table: "SaleLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PartNumber",
                table: "SaleLineModifiers",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AgeRestricted",
                table: "Products",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "DeliveryPrice",
                table: "Products",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsCombo",
                table: "Products",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "TakeawayPrice",
                table: "Products",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AgeCheckedAt",
                table: "Orders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AgeCheckedByUserId",
                table: "Orders",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PriceRuleName",
                table: "OrderLines",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RegularPrice",
                table: "OrderLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PartNumber",
                table: "OrderLineModifiers",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AgeRestricted",
                table: "Categories",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ComboParts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComboParts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ComboParts_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrderLineParts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderLineId = table.Column<int>(type: "int", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    PartName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    ProductName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Options = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ExtraPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderLineParts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderLineParts_OrderLines_OrderLineId",
                        column: x => x.OrderLineId,
                        principalTable: "OrderLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OrderLineParts_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SaleLineParts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SaleLineId = table.Column<int>(type: "int", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    PartName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    ProductName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Options = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ExtraPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SaleLineParts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SaleLineParts_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SaleLineParts_SaleLines_SaleLineId",
                        column: x => x.SaleLineId,
                        principalTable: "SaleLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TimeRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Value = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Days = table.Column<int>(type: "int", nullable: false),
                    StartMinute = table.Column<int>(type: "int", nullable: false),
                    EndMinute = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimeRules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ComboChoices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ComboPartId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    ExtraPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComboChoices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ComboChoices_ComboParts_ComboPartId",
                        column: x => x.ComboPartId,
                        principalTable: "ComboParts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ComboChoices_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TimeRuleTargets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TimeRuleId = table.Column<int>(type: "int", nullable: false),
                    CategoryId = table.Column<int>(type: "int", nullable: true),
                    ProductId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimeRuleTargets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TimeRuleTargets_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TimeRuleTargets_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TimeRuleTargets_TimeRules_TimeRuleId",
                        column: x => x.TimeRuleId,
                        principalTable: "TimeRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_AgeCheckedByUserId",
                table: "Sales",
                column: "AgeCheckedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ComboChoices_ComboPartId",
                table: "ComboChoices",
                column: "ComboPartId");

            migrationBuilder.CreateIndex(
                name: "IX_ComboChoices_ProductId",
                table: "ComboChoices",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ComboParts_ProductId",
                table: "ComboParts",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderLineParts_OrderLineId",
                table: "OrderLineParts",
                column: "OrderLineId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderLineParts_ProductId",
                table: "OrderLineParts",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_SaleLineParts_ProductId",
                table: "SaleLineParts",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_SaleLineParts_SaleLineId",
                table: "SaleLineParts",
                column: "SaleLineId");

            migrationBuilder.CreateIndex(
                name: "IX_TimeRuleTargets_CategoryId",
                table: "TimeRuleTargets",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_TimeRuleTargets_ProductId",
                table: "TimeRuleTargets",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_TimeRuleTargets_TimeRuleId",
                table: "TimeRuleTargets",
                column: "TimeRuleId");

            migrationBuilder.AddForeignKey(
                name: "FK_Sales_Users_AgeCheckedByUserId",
                table: "Sales",
                column: "AgeCheckedByUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Sales_Users_AgeCheckedByUserId",
                table: "Sales");

            migrationBuilder.DropTable(
                name: "ComboChoices");

            migrationBuilder.DropTable(
                name: "OrderLineParts");

            migrationBuilder.DropTable(
                name: "SaleLineParts");

            migrationBuilder.DropTable(
                name: "TimeRuleTargets");

            migrationBuilder.DropTable(
                name: "ComboParts");

            migrationBuilder.DropTable(
                name: "TimeRules");

            migrationBuilder.DropIndex(
                name: "IX_Sales_AgeCheckedByUserId",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "MinimumAge",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "AgeCheckedAt",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "AgeCheckedByUserId",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "PriceRuleName",
                table: "SaleLines");

            migrationBuilder.DropColumn(
                name: "RegularPrice",
                table: "SaleLines");

            migrationBuilder.DropColumn(
                name: "PartNumber",
                table: "SaleLineModifiers");

            migrationBuilder.DropColumn(
                name: "AgeRestricted",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "DeliveryPrice",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "IsCombo",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "TakeawayPrice",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "AgeCheckedAt",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "AgeCheckedByUserId",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PriceRuleName",
                table: "OrderLines");

            migrationBuilder.DropColumn(
                name: "RegularPrice",
                table: "OrderLines");

            migrationBuilder.DropColumn(
                name: "PartNumber",
                table: "OrderLineModifiers");

            migrationBuilder.DropColumn(
                name: "AgeRestricted",
                table: "Categories");
        }
    }
}
