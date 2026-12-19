using HeartLog.DAL.Data;
using HeartLog.DAL.Interfaces;
using HeartLog.DAL.Models;
using Microsoft.EntityFrameworkCore;

namespace HeartLog.DAL.Repositories;

public class EmotionEntriesRepository : IEmotionEntriesRepository
{
    public Task<int> DeleteAllByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _context.EmotionEntries.Where(entry => entry.UserId == userId).ExecuteDeleteAsync(cancellationToken);
    private readonly ApplicationDbContext _context;

    public EmotionEntriesRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<bool> DeleteByIdAndUserIdAsync(Guid entryId, Guid userId, CancellationToken cancellationToken = default)
    {
        // Execute immediately; encrypted selections are stored in the entry row.
        var deletedCount = await _context.EmotionEntries
            .Where(entry => entry.Id == entryId && entry.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        return deletedCount > 0;
    }

    public Task<EmotionEntry?> GetByIdAndUserIdAsync(Guid entryId, Guid userId, CancellationToken cancellationToken = default)
    {
        return _context.EmotionEntries
            .SingleOrDefaultAsync(e => e.Id == entryId && e.UserId == userId, cancellationToken);
    }

    public async Task AddAsync(EmotionEntry emotionEntry, CancellationToken cancellationToken = default)
    {
        await _context.EmotionEntries.AddAsync(emotionEntry, cancellationToken);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> CountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _context.EmotionEntries
            .CountAsync(entry => entry.UserId == userId, cancellationToken);
    }

    public Task<bool> ExistsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _context.EmotionEntries.AnyAsync(entry => entry.UserId == userId, cancellationToken);

    public async Task<DateTime?> GetLatestOccurredAtByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _context.EmotionEntries
            .Where(entry => entry.UserId == userId)
            .MaxAsync(entry => (DateTime?)entry.OccurredAt, cancellationToken);
    }

    public async Task<List<EmotionEntry>> GetAllByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _context.EmotionEntries
            .AsNoTracking()
            .Where(entry => entry.UserId == userId)
            .OrderByDescending(entry => entry.OccurredAt)
            .ThenByDescending(entry => entry.CreatedAt)
            .ToListAsync(cancellationToken);
    }
}
