using HeartLog.DAL.Data;
using HeartLog.DAL.Interfaces;
using HeartLog.DAL.Models;
using Microsoft.EntityFrameworkCore;

namespace HeartLog.DAL.Repositories;

public sealed class AgreementRepository(ApplicationDbContext db) : IAgreementRepository
{
    public Task<List<AgreementEvent>> GetEventsAsync(Guid userId, CancellationToken ct = default) =>
        db.AgreementEvents.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct);
    public Task<List<AgreementEvent>> GetSubmissionAsync(Guid userId, Guid submissionId, CancellationToken ct = default) =>
        db.AgreementEvents.AsNoTracking().Where(x => x.UserId == userId && x.SubmissionId == submissionId).ToListAsync(ct);
    public Task<string?> GetLatestActionAsync(Guid userId, string key, CancellationToken ct = default) =>
        db.AgreementEvents.AsNoTracking().Where(x => x.UserId == userId && x.AgreementKey == key)
            .OrderByDescending(x => x.OccurredAtUtc).ThenByDescending(x => x.Id).Select(x => x.Action).FirstOrDefaultAsync(ct);
    public void AddEvents(IEnumerable<AgreementEvent> events) => db.AgreementEvents.AddRange(events);
    public async Task DeleteExpiredIntentsAsync(DateTime now, CancellationToken ct = default) =>
        await db.RegistrationIntents.Where(x => x.ExpiresAtUtc <= now).ExecuteDeleteAsync(ct);
    public void AddIntent(RegistrationIntent intent) => db.RegistrationIntents.Add(intent);
    public Task<RegistrationIntent?> GetIntentAsync(string hash, CancellationToken ct = default) =>
        db.RegistrationIntents.SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
    public async Task<bool> TryConsumeIntentAsync(Guid id, DateTime now, CancellationToken ct = default) =>
        await db.RegistrationIntents.Where(x => x.Id == id && x.ConsumedAtUtc == null && x.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(x => x.SetProperty(i => i.ConsumedAtUtc, now), ct) == 1;
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}
