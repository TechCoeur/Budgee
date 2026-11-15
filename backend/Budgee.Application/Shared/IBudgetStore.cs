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
}
