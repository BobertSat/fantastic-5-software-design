using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EuroGlobe.Investments.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSnapshotNetInvested : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "net_invested_eur",
                schema: "investments",
                table: "portfolio_snapshots",
                type: "numeric(19,2)",
                nullable: false,
                defaultValue: 0m);

            // Existing snapshots: buys minus sale payouts up to the snapshot's run (22:00 UTC, ADR-I009).
            migrationBuilder.Sql(
                """
                UPDATE investments.portfolio_snapshots s
                SET net_invested_eur = COALESCE((
                    SELECT SUM(CASE WHEN o.side = 'Sell' THEN -o.amount_eur ELSE o.amount_eur END)
                    FROM investments.orders o
                    WHERE o.user_id = s.user_id
                      AND o.executed_at < (s.date + TIME '22:00') AT TIME ZONE 'UTC'), 0);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "net_invested_eur",
                schema: "investments",
                table: "portfolio_snapshots");
        }
    }
}
