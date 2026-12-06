using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EuroGlobe.Mortgages.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEarlyRepayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "mortgage_early_repayments",
                schema: "mortgages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    mortgage_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    old_payment = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                    new_payment = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                    old_term_months = table.Column<int>(type: "integer", nullable: false),
                    new_term_months = table.Column<int>(type: "integer", nullable: false),
                    interest_saved = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mortgage_early_repayments", x => x.id);
                    table.ForeignKey(
                        name: "fk_mortgage_early_repayments_mortgages_mortgage_id",
                        column: x => x.mortgage_id,
                        principalSchema: "mortgages",
                        principalTable: "mortgages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_mortgage_early_repayments_mortgage_id_at",
                schema: "mortgages",
                table: "mortgage_early_repayments",
                columns: new[] { "mortgage_id", "at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mortgage_early_repayments",
                schema: "mortgages");
        }
    }
}
