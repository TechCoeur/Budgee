using System.Linq.Expressions;
using Budgee.Application.Account;
using Budgee.Application.Shared;
using Budgee.Domain.Identity;
using Budgee.Domain.Income;
using Budgee.Domain.Shared;

namespace Budgee.Tests;

public sealed class AccountExportTests
{
    [Fact]
    public async Task ExportIncludesEveryPageAndOnlyTheSupportedCategories()
    {
        var store = new PagedStore();
        store.Set(new Wallet { Id = Guid.NewGuid(), Currency = "PHP", Timezone = "Asia/Manila" });
        for (var i = 0; i < 205; i++)
            store.Set(new IncomeEvent { Id = Guid.Parse($"00000000-0000-0000-0000-{i + 1:x12}"), Name = $"Income {i}" });

        var result = await new AccountExportService(store, TimeProvider.System).Generate(CancellationToken.None);

        Assert.Equal(1, result.SchemaVersion);
        Assert.Equal("PHP", result.Currency);
        Assert.Equal("Asia/Manila", result.Timezone);
        Assert.Equal(205, result.IncomeEvents.Count);
        Assert.Equal(2, store.PagesFor<IncomeEvent>());
        Assert.Single(result.Wallets);
        Assert.Empty(result.Payments);
    }

    private sealed class PagedStore : IBudgetStore
    {
        public Task<PlanSnapshot> PlanSnapshot(DateOnly from, DateOnly end, CancellationToken ct = default) => throw new NotSupportedException();
        private readonly Dictionary<Type, List<OwnedRecord>> _records = new();
        private readonly Dictionary<Type, int> _pages = new();
        public void Set<T>(T record) where T : OwnedRecord =>
            (_records.TryGetValue(typeof(T), out var list) ? list : _records[typeof(T)] = []).Add(record);
        public int PagesFor<T>() where T : OwnedRecord => _pages.GetValueOrDefault(typeof(T));
        public Task<RecordPage<T>> Page<T>(Guid? afterId, int limit, CancellationToken ct = default) where T : OwnedRecord
        {
            _pages[typeof(T)] = PagesFor<T>() + 1;
            var rows = _records.GetValueOrDefault(typeof(T), []).Cast<T>()
                .Where(x => afterId is null || x.Id.CompareTo(afterId.Value) > 0)
                .OrderBy(x => x.Id).Take(limit + 1).ToList();
            var more = rows.Count > limit;
            if (more) rows.RemoveAt(limit);
            return Task.FromResult(new RecordPage<T>(rows, more ? rows[^1].Id : null));
        }
        public Task<List<T>> List<T>(Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default) where T : OwnedRecord => throw new NotSupportedException();
        public Task<T?> Find<T>(Guid id, CancellationToken ct = default) where T : OwnedRecord => throw new NotSupportedException();
        public void Add<T>(T entity) where T : OwnedRecord => throw new NotSupportedException();
        public Task<T> Mutate<T>(Guid key, string fingerprint, Func<Task<T>> action, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
