using System.Linq.Expressions;
using Budgee.Domain.Shared;
namespace Budgee.Application.Shared;

public interface ICurrentUser { Guid Id { get; } }
public sealed record RecordPage<T>(IReadOnlyList<T> Items, Guid? NextCursor);
public interface IBudgetStore
{
    Task<List<T>> List<T>(Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default) where T : OwnedRecord;
    Task<RecordPage<T>> Page<T>(Guid? afterId, int limit, CancellationToken ct = default) where T : OwnedRecord;
    Task<T?> Find<T>(Guid id, CancellationToken ct = default) where T : OwnedRecord;
    void Add<T>(T entity) where T : OwnedRecord;
    Task<T> Mutate<T>(Guid key, string fingerprint, Func<Task<T>> action, CancellationToken ct = default);

    /// <summary>
    /// Every record a read-only plan (Home, By payday) needs, read in one database round trip and one
    /// consistent snapshot. Rows are a superset: callers apply the same filters as their tracked reads.
    /// </summary>
    Task<PlanSnapshot> PlanSnapshot(DateOnly from, DateOnly end, CancellationToken ct = default);
}

/// <summary>
/// Untracked rows for a read-only plan. Obligations: unpaid and due by the horizon or reserved, every
/// planned payment's bill, and part-paid ones due from <c>from</c> to the horizon. Income: not
/// cancelled, expected from <c>from</c> on. Wallets, goals, debts, cards and planned payments: all.
/// </summary>
public sealed record PlanSnapshot(
    List<Budgee.Domain.Identity.Wallet> Wallets,
    List<Budgee.Domain.Savings.SavingsGoal> Goals,
    List<Budgee.Domain.Obligations.Debt> Debts,
    List<Budgee.Domain.Obligations.Obligation> Obligations,
    List<Budgee.Domain.Cards.Card> Cards,
    List<Budgee.Domain.Planning.PlannedPayment> Plans,
    List<Budgee.Domain.Income.IncomeEvent> Income)
{
    public List<T> Rows<T>() where T : OwnedRecord => (this switch
    {
        _ when typeof(T) == typeof(Budgee.Domain.Identity.Wallet) => Wallets.Cast<T>(),
        _ when typeof(T) == typeof(Budgee.Domain.Savings.SavingsGoal) => Goals.Cast<T>(),
        _ when typeof(T) == typeof(Budgee.Domain.Obligations.Debt) => Debts.Cast<T>(),
        _ when typeof(T) == typeof(Budgee.Domain.Obligations.Obligation) => Obligations.Cast<T>(),
        _ when typeof(T) == typeof(Budgee.Domain.Cards.Card) => Cards.Cast<T>(),
        _ when typeof(T) == typeof(Budgee.Domain.Planning.PlannedPayment) => Plans.Cast<T>(),
        _ when typeof(T) == typeof(Budgee.Domain.Income.IncomeEvent) => Income.Cast<T>(),
        _ => throw new InvalidOperationException($"{typeof(T).Name} is not part of a plan snapshot.")
    }).ToList();
}
