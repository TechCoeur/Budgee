using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG56DebtPaymentEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HasReceipt",
                schema: "budgee",
                table: "payments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Reference",
                schema: "budgee",
                table: "payments",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "payment_receipts",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    FileName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Data = table.Column<byte[]>(type: "bytea", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_receipts", x => x.Id);
                    table.UniqueConstraint("AK_payment_receipts_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("payment_receipt_size", "octet_length(\"Data\") BETWEEN 1 AND 2000000");
                    table.ForeignKey(
                        name: "FK_payment_receipts_payments_UserId_PaymentId",
                        columns: x => new { x.UserId, x.PaymentId },
                        principalSchema: "budgee",
                        principalTable: "payments",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_payment_receipts_UserId",
                schema: "budgee",
                table: "payment_receipts",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_payment_receipts_UserId_PaymentId",
                schema: "budgee",
                table: "payment_receipts",
                columns: new[] { "UserId", "PaymentId" },
                unique: true);

            // Receipts are private, tenant-scoped and append-only for the runtime role. Account
            // deletion removes them through the cascade from payments.
            migrationBuilder.Sql("ALTER TABLE budgee.payment_receipts ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.payment_receipts FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("CREATE POLICY tenant_isolation ON budgee.payment_receipts USING (\"UserId\"::text = current_setting('budgee.user_id', true)) WITH CHECK (\"UserId\"::text = current_setting('budgee.user_id', true));");
            migrationBuilder.Sql("REVOKE ALL ON budgee.payment_receipts FROM PUBLIC;");
            migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT ON budgee.payment_receipts TO budgee_api; END IF; END $$;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "payment_receipts",
                schema: "budgee");

            migrationBuilder.DropColumn(
                name: "HasReceipt",
                schema: "budgee",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "Reference",
                schema: "budgee",
                table: "payments");
        }
    }
}
