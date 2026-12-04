using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EuroGlobe.Mortgages.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransitionSequence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_mortgage_state_transitions_mortgage_id_at",
                schema: "mortgages",
                table: "mortgage_state_transitions");

            migrationBuilder.AddColumn<int>(
                name: "last_transition_sequence",
                schema: "mortgages",
                table: "mortgages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "sequence",
                schema: "mortgages",
                table: "mortgage_state_transitions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Number existing transitions per mortgage in time order before the unique index is created.
            migrationBuilder.Sql(@"
                UPDATE mortgages.mortgage_state_transitions AS t
                SET sequence = ordered.n
                FROM (SELECT id, row_number() OVER (PARTITION BY mortgage_id ORDER BY at, id) AS n
                      FROM mortgages.mortgage_state_transitions) AS ordered
                WHERE t.id = ordered.id;

                UPDATE mortgages.mortgages AS m
                SET last_transition_sequence = COALESCE(
                    (SELECT max(t.sequence) FROM mortgages.mortgage_state_transitions AS t WHERE t.mortgage_id = m.id), 0);");

            migrationBuilder.CreateIndex(
                name: "ix_mortgage_state_transitions_mortgage_id_sequence",
                schema: "mortgages",
                table: "mortgage_state_transitions",
                columns: new[] { "mortgage_id", "sequence" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_mortgage_state_transitions_mortgage_id_sequence",
                schema: "mortgages",
                table: "mortgage_state_transitions");

            migrationBuilder.DropColumn(
                name: "last_transition_sequence",
                schema: "mortgages",
                table: "mortgages");

            migrationBuilder.DropColumn(
                name: "sequence",
                schema: "mortgages",
                table: "mortgage_state_transitions");

            migrationBuilder.CreateIndex(
                name: "ix_mortgage_state_transitions_mortgage_id_at",
                schema: "mortgages",
                table: "mortgage_state_transitions",
                columns: new[] { "mortgage_id", "at" });
        }
    }
}
