namespace HeartLog.BLL.Interfaces;

public interface IJournalConsentService
{
    Task<string> GetStatusAsync(Guid userId, CancellationToken cancellationToken = default);
}
