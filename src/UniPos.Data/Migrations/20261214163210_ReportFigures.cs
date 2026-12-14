using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UniPos.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReportFigures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "UnitCost",
                table: "IngredientMovements",
                type: "decimal(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            // What was used before this version: at today's cost, the only one known.
            migrationBuilder.Sql(
                "UPDATE m SET m.UnitCost = i.PackCost / i.PackSize FROM IngredientMovements m " +
                "JOIN Ingredients i ON i.Id = m.IngredientId WHERE i.PackSize > 0;");

            migrationBuilder.CreateIndex(
                name: "IX_IngredientMovements_CreatedAt",
                table: "IngredientMovements",
                column: "CreatedAt")
                .Annotation("SqlServer:Include", new[] { "IngredientId", "Type", "QuantityChange", "UnitCost" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IngredientMovements_CreatedAt",
                table: "IngredientMovements");

            migrationBuilder.DropColumn(
                name: "UnitCost",
                table: "IngredientMovements");
        }
    }
}
