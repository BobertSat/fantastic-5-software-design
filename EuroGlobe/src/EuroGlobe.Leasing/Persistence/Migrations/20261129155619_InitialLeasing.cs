using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace EuroGlobe.Leasing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialLeasing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "leasing");

            migrationBuilder.CreateTable(
                name: "vehicles",
                schema: "leasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    vin = table.Column<string>(type: "character varying(17)", maxLength: 17, nullable: false),
                    price = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    stock = table.Column<int>(type: "integer", nullable: false),
                    dealer_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "leasing_contracts",
                schema: "leasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    term_months = table.Column<int>(type: "integer", nullable: false),
                    annual_km = table.Column<int>(type: "integer", nullable: false),
                    vehicle_price = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    down_payment = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    residual_value = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    base_insurance = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    has_extended_warranty = table.Column<bool>(type: "boolean", nullable: false),
                    has_travel_coverage = table.Column<bool>(type: "boolean", nullable: false),
                    insurance_monthly_price = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    monthly_fee = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    billing_anchor = table.Column<DateOnly>(type: "date", nullable: true),
                    next_billing_date = table.Column<DateOnly>(type: "date", nullable: true),
                    last_payment_on = table.Column<DateOnly>(type: "date", nullable: true),
                    payments_made = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leasing_contracts", x => x.id);
                    table.ForeignKey(
                        name: "fk_leasing_contracts_vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalSchema: "leasing",
                        principalTable: "vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "leasing",
                table: "vehicles",
                columns: new[] { "id", "dealer_name", "model", "price", "stock", "vin" },
                values: new object[,]
                {
                    { new Guid("3f1c2a90-6b1e-4c2e-9a51-0a7d4e5b1001"), "Audi Vilnius", "Audi Q4 45 e-tron", 56200m, 3, "WAUZZZF40RA000001" },
                    { new Guid("3f1c2a90-6b1e-4c2e-9a51-0a7d4e5b1002"), "Tesla Vilnius", "Tesla Model 3 Long Range", 49990m, 5, "5YJ3E1EB0RF000002" },
                    { new Guid("3f1c2a90-6b1e-4c2e-9a51-0a7d4e5b1003"), "Porsche Vilnius", "Porsche Taycan 4S", 120000m, 2, "WP0ZZZY1ZRS000003" },
                    { new Guid("3f1c2a90-6b1e-4c2e-9a51-0a7d4e5b1004"), "VW Vilnius", "Volkswagen ID.4", 45500m, 0, "WVGZZZE2ZRP000004" }
                });

            migrationBuilder.CreateIndex(
                name: "ix_leasing_contracts_state_next_billing_date",
                schema: "leasing",
                table: "leasing_contracts",
                columns: new[] { "state", "next_billing_date" });

            migrationBuilder.CreateIndex(
                name: "ix_leasing_contracts_user_id",
                schema: "leasing",
                table: "leasing_contracts",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_leasing_contracts_vehicle_id",
                schema: "leasing",
                table: "leasing_contracts",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_vin",
                schema: "leasing",
                table: "vehicles",
                column: "vin",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "leasing_contracts",
                schema: "leasing");

            migrationBuilder.DropTable(
                name: "vehicles",
                schema: "leasing");
        }
    }
}
