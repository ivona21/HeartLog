namespace HeartLog.DAL.Interfaces;

public interface IJournalLock
{
    Task AcquireAsync(Guid userId, CancellationToken cancellationToken = default);
    Task WithLockAsync(Guid userId, Func<Task> action, CancellationToken cancellationToken = default);
}
