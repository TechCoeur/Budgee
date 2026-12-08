using System.Linq.Expressions;
using System.Text.Json;
using Budgee.Application.Shared;
using Budgee.Domain.Audit;
using Budgee.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
namespace Budgee.Infrastructure.Persistence;

public sealed class BudgetStore(BudgeeDbContext db, ICurrentUser user) : IBudgetStore
{
    public async Task<List<T>> List<T>(Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default) where T : OwnedRecord
    {
        IQueryable<T> query = db.Set<T>();
        if (predicate is not null) query = query.Where(predicate);
        var records = await query.Take(5001).ToListAsync(ct);
        Rules.Require(records.Count <= 5000, "RECORD_LIMIT", "This preview supports up to 5,000 records per query.", 409);
        return records;
    }
    public async Task<RecordPage<T>> Page<T>(Guid? afterId, int limit, CancellationToken ct = default) where T : OwnedRecord
    {
        Rules.Require(limit is >= 1 and <= 200, "INVALID_PAGE_SIZE", "Page size must be between 1 and 200.");
        IQueryable<T> query = db.Set<T>().AsNoTracking();
        if (afterId is { } cursor)
        {
            Rules.Require(cursor != Guid.Empty, "INVALID_CURSOR", "The page cursor is invalid.");
            query = query.Where(x => x.Id.CompareTo(cursor) > 0);
        }
        var rows = await query.OrderBy(x => x.Id).Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(limit);
        return new(rows, hasMore ? rows[^1].Id : null);
    }
    // Plain property names: each json_agg row is keyed by column name, which is the property name.
    private static readonly JsonSerializerOptions SnapshotJson = new();

    public async Task<PlanSnapshot> PlanSnapshot(DateOnly from, DateOnly end, CancellationToken ct = default)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            // One statement, so every table is read from the same snapshot. Row-level security still limits
            // each table to the tenant; the UserId filters are defense in depth and use the UserId indexes.
            command.CommandText = """
                SELECT json_build_object(
                  'wallets', (SELECT coalesce(json_agg(t), '[]') FROM budgee.wallets t WHERE t."UserId" = @user),
                  'goals', (SELECT coalesce(json_agg(t), '[]') FROM budgee.savings_goals t WHERE t."UserId" = @user),
                  'debts', (SELECT coalesce(json_agg(t), '[]') FROM budgee.debts t WHERE t."UserId" = @user),
                  'cards', (SELECT coalesce(json_agg(t), '[]') FROM budgee.cards t WHERE t."UserId" = @user),
                  'plans', (SELECT coalesce(json_agg(t), '[]') FROM budgee.planned_payments t WHERE t."UserId" = @user),
                  'obligations', (SELECT coalesce(json_agg(t), '[]') FROM budgee.obligations t WHERE t."UserId" = @user AND (
                      (NOT t."IsCancelled" AND (t."DueOn" <= @end OR t."ReservedMinor" > 0) AND t."PaidMinor" < t."AmountMinor")
                      OR t."Id" IN (SELECT p."ObligationId" FROM budgee.planned_payments p WHERE p."UserId" = @user AND p."ObligationId" IS NOT NULL)
                      OR (NOT t."IsCancelled" AND t."PaidMinor" > 0 AND t."DueOn" >= @from AND t."DueOn" <= @end))),
                  'income', (SELECT coalesce(json_agg(t), '[]') FROM budgee.income_events t
                      WHERE t."UserId" = @user AND t."CancelledAt" IS NULL AND t."ExpectedOn" >= @from)
                )::text
                """;
            AddParameter(command, "user", user.Id);
            AddParameter(command, "from", from);
            AddParameter(command, "end", end);
            var json = (string)(await command.ExecuteScalarAsync(ct))!;
            var rows = JsonSerializer.Deserialize<SnapshotRows>(json, SnapshotJson)!;
            return new(rows.wallets, rows.goals, rows.debts, rows.obligations, rows.cards, rows.plans, rows.income);
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    private static void AddParameter(System.Data.Common.DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

#pragma warning disable IDE1006 // JSON keys from the snapshot query
    private sealed record SnapshotRows(
        List<Budgee.Domain.Identity.Wallet> wallets, List<Budgee.Domain.Savings.SavingsGoal> goals,
        List<Budgee.Domain.Obligations.Debt> debts, List<Budgee.Domain.Obligations.Obligation> obligations,
        List<Budgee.Domain.Cards.Card> cards, List<Budgee.Domain.Planning.PlannedPayment> plans,
        List<Budgee.Domain.Income.IncomeEvent> income);
#pragma warning restore IDE1006

    public Task<T?> Find<T>(Guid id, CancellationToken ct = default) where T : OwnedRecord
    {
        var pending = db.Set<T>().Local.SingleOrDefault(x => x.Id == id && x.UserId == user.Id);
        return pending is null ? db.Set<T>().SingleOrDefaultAsync(x => x.Id == id, ct) : Task.FromResult<T?>(pending);
    }
    public void Add<T>(T entity) where T : OwnedRecord => db.Set<T>().Add(entity);
    public async Task<T> Mutate<T>(Guid key, string fingerprint, Func<Task<T>> action, CancellationToken ct = default)
    {
        Rules.Require(key != Guid.Empty, "IDEMPOTENCY_REQUIRED", "Provide a nonempty UUID Idempotency-Key header.");
        Rules.Require(user.Id != Guid.Empty, "FORBIDDEN", "A registered user session is required.", 403);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serialize this user's writes across every API instance, before reading the receipt or cash balance.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({user.Id.ToString()}, 0))", ct);
        var deletion = await db.Database.SqlQueryRaw<string>("SELECT coalesce(budgee.deletion_phase(), '') AS \"Value\"").SingleAsync(ct);
        Rules.Require(deletion.Length == 0, "ACCOUNT_DELETION_PENDING", "This account is being deleted.", 409);
        var receipt = await db.Set<MutationReceipt>().SingleOrDefaultAsync(x => x.Key == key, ct);
        if (receipt is not null)
        {
            Rules.Require(receipt.Fingerprint == fingerprint, "IDEMPOTENCY_CONFLICT", "This request key was already used for different input.", 409);
            return JsonSerializer.Deserialize<T>(receipt.ResultJson)!;
        }
        var result = await action();
        db.Add(new MutationReceipt { UserId = user.Id, Key = key, Fingerprint = fingerprint, ResultJson = JsonSerializer.Serialize(result) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }
}
