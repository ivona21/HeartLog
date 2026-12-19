using HeartLog.DAL.Models;

namespace HeartLog.DAL.Interfaces;

public interface IAgreementRepository
{
    Task<List<AgreementEvent>> GetEventsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<List<AgreementEvent>> GetSubmissionAsync(Guid userId, Guid submissionId, CancellationToken cancellationToken = default);
    Task<string?> GetLatestActionAsync(Guid userId, string key, CancellationToken cancellationToken = default);
    void AddEvents(IEnumerable<AgreementEvent> events);
    Task DeleteExpiredIntentsAsync(DateTime now, CancellationToken cancellationToken = default);
    void AddIntent(RegistrationIntent intent);
    Task<RegistrationIntent?> GetIntentAsync(string hash, CancellationToken cancellationToken = default);
    Task<bool> TryConsumeIntentAsync(Guid id, DateTime now, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
