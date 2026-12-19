using HeartLog.DAL.Data;
using HeartLog.DAL.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HeartLog.DAL.Repositories;

public sealed class JournalLock(ApplicationDbContext db) : IJournalLock
{
    public async Task AcquireAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var key = $"heartlog:journal:{userId}";
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }

    public async Task WithLockAsync(Guid userId, Func<Task> action, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AcquireAsync(userId, cancellationToken);
        await action();
        await transaction.CommitAsync(cancellationToken);
    }
}
