using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EuroGlobe.Investments.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRoundUpReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "round_up_receipts",
                schema: "investments",
                columns: table => new
                {
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rounded_amount_eur = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                    amount_eur = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_round_up_receipts", x => x.transaction_id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_round_up_receipts_status",
                schema: "investments",
                table: "round_up_receipts",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_round_up_receipts_user_id_created_at",
                schema: "investments",
                table: "round_up_receipts",
                columns: new[] { "user_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "round_up_receipts",
                schema: "investments");
        }
    }
}
