using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;

#nullable disable
namespace Budgee.Infrastructure.Persistence.Migrations;

[DbContext(typeof(BudgeeDbContext))]
[Migration("20261115170000_BG15PaginationAndBG16IncomeLifecycle")]
public partial class BG15PaginationAndBG16IncomeLifecycle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(name: "ActualAmountMinor", schema: "budgee", table: "income_events", type: "bigint", nullable: true);
        migrationBuilder.AddColumn<DateOnly>(name: "AnchorOn", schema: "budgee", table: "income_events", type: "date", nullable: false, defaultValue: new DateOnly(1, 1, 1));
        migrationBuilder.AddColumn<DateTimeOffset>(name: "CancelledAt", schema: "budgee", table: "income_events", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<int>(name: "Frequency", schema: "budgee", table: "income_events", type: "integer", nullable: false, defaultValue: 0);
        migrationBuilder.AddColumn<DateOnly>(name: "ReceivedOn", schema: "budgee", table: "income_events", type: "date", nullable: true);
        migrationBuilder.AddColumn<bool>(name: "SourceActive", schema: "budgee", table: "income_events", type: "boolean", nullable: false, defaultValue: true);
        migrationBuilder.Sql("UPDATE budgee.income_events e SET \"AnchorOn\" = s.first_on FROM (SELECT \"UserId\", \"SourceId\", MIN(\"ExpectedOn\") AS first_on FROM budgee.income_events GROUP BY \"UserId\", \"SourceId\") s WHERE e.\"UserId\" = s.\"UserId\" AND e.\"SourceId\" = s.\"SourceId\";");
        migrationBuilder.Sql("UPDATE budgee.income_events SET \"ActualAmountMinor\" = \"AmountMinor\" WHERE \"ConfirmedAt\" IS NOT NULL;");
        migrationBuilder.AddCheckConstraint(name: "income_actual_amount", schema: "budgee", table: "income_events", sql: "\"ActualAmountMinor\" IS NULL OR \"ActualAmountMinor\" > 0");
        migrationBuilder.AddCheckConstraint(name: "income_receipt_facts", schema: "budgee", table: "income_events", sql: "\"ConfirmedAt\" IS NULL OR \"ActualAmountMinor\" IS NOT NULL");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "income_actual_amount", schema: "budgee", table: "income_events");
        migrationBuilder.DropCheckConstraint(name: "income_receipt_facts", schema: "budgee", table: "income_events");
        migrationBuilder.DropColumn(name: "ActualAmountMinor", schema: "budgee", table: "income_events");
        migrationBuilder.DropColumn(name: "AnchorOn", schema: "budgee", table: "income_events");
        migrationBuilder.DropColumn(name: "CancelledAt", schema: "budgee", table: "income_events");
        migrationBuilder.DropColumn(name: "Frequency", schema: "budgee", table: "income_events");
        migrationBuilder.DropColumn(name: "ReceivedOn", schema: "budgee", table: "income_events");
        migrationBuilder.DropColumn(name: "SourceActive", schema: "budgee", table: "income_events");
    }
}
