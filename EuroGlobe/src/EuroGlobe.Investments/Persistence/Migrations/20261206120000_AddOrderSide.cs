using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EuroGlobe.Investments.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderSide : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Every order saved before selling existed (ADR-I010) is a buy.
            migrationBuilder.AddColumn<string>(
                name: "side",
                schema: "investments",
                table: "orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Buy");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "side",
                schema: "investments",
                table: "orders");
        }
    }
}
