using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EuroGlobe.Vaults.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialVaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "vaults");

            migrationBuilder.CreateTable(
                name: "vaults",
                schema: "vaults",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    currency = table.Column<string>(type: "char(3)", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    threshold = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    iban = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vaults", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vault_members",
                schema: "vaults",
                columns: table => new
                {
                    vault_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    invited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    responded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vault_members", x => new { x.vault_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_vault_members_vaults_vault_id",
                        column: x => x.vault_id,
                        principalSchema: "vaults",
                        principalTable: "vaults",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_vault_members_user_id",
                schema: "vaults",
                table: "vault_members",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_vaults_iban",
                schema: "vaults",
                table: "vaults",
                column: "iban",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "vault_members",
                schema: "vaults");

            migrationBuilder.DropTable(
                name: "vaults",
                schema: "vaults");
        }
    }
}
