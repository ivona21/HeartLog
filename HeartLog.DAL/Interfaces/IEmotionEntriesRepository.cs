using HeartLog.DAL.Models;

namespace HeartLog.DAL.Interfaces;

public interface IEmotionEntriesRepository
{
    Task<int> DeleteAllByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<bool> DeleteByIdAndUserIdAsync(Guid entryId, Guid userId, CancellationToken cancellationToken = default);
    Task<EmotionEntry?> GetByIdAndUserIdAsync(Guid entryId, Guid userId, CancellationToken cancellationToken = default);
    Task AddAsync(EmotionEntry emotionEntry, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<int> CountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<bool> ExistsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<DateTime?> GetLatestOccurredAtByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<List<EmotionEntry>> GetAllByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
}
