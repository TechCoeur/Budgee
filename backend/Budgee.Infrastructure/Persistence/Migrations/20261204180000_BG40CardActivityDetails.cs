using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG40CardActivityDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ExpectedInterestMinor",
                schema: "budgee",
                table: "card_entries",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExpectedInterestRateBps",
                schema: "budgee",
                table: "card_entries",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "HasApprovalSlip",
                schema: "budgee",
                table: "card_entries",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "InstallmentMonths",
                schema: "budgee",
                table: "card_entries",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ItemReference",
                schema: "budgee",
                table: "card_entries",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Merchant",
                schema: "budgee",
                table: "card_entries",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PaymentPlan",
                schema: "budgee",
                table: "card_entries",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "card_entry_attachments",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CardEntryId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    FileName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Data = table.Column<byte[]>(type: "bytea", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_card_entry_attachments", x => x.Id);
                    table.UniqueConstraint("AK_card_entry_attachments_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("card_slip_size", "octet_length(\"Data\") BETWEEN 1 AND 2000000");
                    table.ForeignKey(
                        name: "FK_card_entry_attachments_card_entries_UserId_CardEntryId",
                        columns: x => new { x.UserId, x.CardEntryId },
                        principalSchema: "budgee",
                        principalTable: "card_entries",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_card_entry_attachments_UserId",
                schema: "budgee",
                table: "card_entry_attachments",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_card_entry_attachments_UserId_CardEntryId",
                schema: "budgee",
                table: "card_entry_attachments",
                columns: new[] { "UserId", "CardEntryId" },
                unique: true);

            migrationBuilder.Sql("ALTER TABLE budgee.card_entry_attachments ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.card_entry_attachments FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("CREATE POLICY tenant_isolation ON budgee.card_entry_attachments USING (\"UserId\"::text = current_setting('budgee.user_id', true)) WITH CHECK (\"UserId\"::text = current_setting('budgee.user_id', true));");
            migrationBuilder.Sql("REVOKE ALL ON budgee.card_entry_attachments FROM PUBLIC;");
            migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT ON budgee.card_entry_attachments TO budgee_api; END IF; END $$;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "card_entry_attachments",
                schema: "budgee");

            migrationBuilder.DropColumn(
                name: "ExpectedInterestMinor",
                schema: "budgee",
                table: "card_entries");

            migrationBuilder.DropColumn(
                name: "ExpectedInterestRateBps",
                schema: "budgee",
                table: "card_entries");

            migrationBuilder.DropColumn(
                name: "HasApprovalSlip",
                schema: "budgee",
                table: "card_entries");

            migrationBuilder.DropColumn(
                name: "InstallmentMonths",
                schema: "budgee",
                table: "card_entries");

            migrationBuilder.DropColumn(
                name: "ItemReference",
                schema: "budgee",
                table: "card_entries");

            migrationBuilder.DropColumn(
                name: "Merchant",
                schema: "budgee",
                table: "card_entries");

            migrationBuilder.DropColumn(
                name: "PaymentPlan",
                schema: "budgee",
                table: "card_entries");
        }
    }
}
