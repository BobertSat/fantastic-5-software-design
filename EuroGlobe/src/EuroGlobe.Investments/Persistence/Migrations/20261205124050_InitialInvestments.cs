using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EuroGlobe.Investments.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialInvestments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "investments");

            migrationBuilder.CreateTable(
                name: "orders",
                schema: "investments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_symbol = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    amount_eur = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                    price_eur = table.Column<decimal>(type: "numeric(19,8)", nullable: false),
                    units = table.Column<decimal>(type: "numeric(28,10)", nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    executed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_orders", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "portfolio_snapshots",
                schema: "investments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    value_eur = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                    invested_eur = table.Column<decimal>(type: "numeric(19,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_portfolio_snapshots", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "portfolios",
                schema: "investments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_portfolios", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "price_quotes",
                schema: "investments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_symbol = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    price_eur = table.Column<decimal>(type: "numeric(19,8)", nullable: false),
                    fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    source = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_quotes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "round_up_settings",
                schema: "investments",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    multiplier = table.Column<int>(type: "integer", nullable: false),
                    allocations = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_round_up_settings", x => x.user_id);
                });

            migrationBuilder.CreateTable(
                name: "holdings",
                schema: "investments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_symbol = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    units = table.Column<decimal>(type: "numeric(28,10)", nullable: false),
                    cost_basis_eur = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                    portfolio_id = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_holdings", x => x.id);
                    table.ForeignKey(
                        name: "fk_holdings_portfolios_portfolio_id",
                        column: x => x.portfolio_id,
                        principalSchema: "investments",
                        principalTable: "portfolios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_holdings_portfolio_id_asset_symbol",
                schema: "investments",
                table: "holdings",
                columns: new[] { "portfolio_id", "asset_symbol" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_orders_source_transaction_id_asset_symbol",
                schema: "investments",
                table: "orders",
                columns: new[] { "source_transaction_id", "asset_symbol" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_orders_user_id_executed_at",
                schema: "investments",
                table: "orders",
                columns: new[] { "user_id", "executed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_portfolio_snapshots_user_id_date",
                schema: "investments",
                table: "portfolio_snapshots",
                columns: new[] { "user_id", "date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_portfolios_user_id",
                schema: "investments",
                table: "portfolios",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_price_quotes_asset_symbol_fetched_at",
                schema: "investments",
                table: "price_quotes",
                columns: new[] { "asset_symbol", "fetched_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "holdings",
                schema: "investments");

            migrationBuilder.DropTable(
                name: "orders",
                schema: "investments");

            migrationBuilder.DropTable(
                name: "portfolio_snapshots",
                schema: "investments");

            migrationBuilder.DropTable(
                name: "price_quotes",
                schema: "investments");

            migrationBuilder.DropTable(
                name: "round_up_settings",
                schema: "investments");

            migrationBuilder.DropTable(
                name: "portfolios",
                schema: "investments");
        }
    }
}
