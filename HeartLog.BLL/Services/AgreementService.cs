using HeartLog.BLL.Interfaces;
using HeartLog.BLL.Models.Agreements;
using HeartLog.DAL.Interfaces;
using HeartLog.DAL.Models;
using Microsoft.Extensions.Options;

namespace HeartLog.BLL.Services;

public sealed class AgreementService(IAgreementRepository repository, IUserRepository users, LegalRelease legal, IOptions<LegalSettings> options, IEmotionEntriesRepository entries, IJournalLock journalLock) : IAgreementService
{
    private bool AllowLegacy => options.Value.AllowLegacyClients;

    public IReadOnlyList<LegalRequirement> GetRequirements() =>
    [
        new(AgreementCatalog.Terms, legal.Terms.Version, legal.Terms.Sha256, AgreementCatalog.TermsUrl, AgreementCatalog.TermsStatement),
        new(AgreementCatalog.PrivacyPolicy, legal.Privacy.Version, legal.Privacy.Sha256, AgreementCatalog.PrivacyPolicyUrl, AgreementCatalog.TermsStatement)
    ];

    public LegalRelease GetLegalRelease() => legal;

    public async Task<IReadOnlyList<AgreementStatus>> GetStatusAsync(Guid userId, CancellationToken ct = default)
    {
        var events = await repository.GetEventsAsync(userId, ct);
        return GetRequirements().Select(requirement =>
        {
            var latest = events.Where(x => x.AgreementKey == requirement.Key)
                .OrderByDescending(x => x.OccurredAtUtc).ThenByDescending(x => x.Id).FirstOrDefault();
            return new AgreementStatus(requirement.Key, requirement.Version, requirement.Sha256, requirement.Url, requirement.Statement,
                latest?.Version, latest?.Action, latest is null || latest.Action == AgreementAction.Withdrawn || latest.Version != requirement.Version || latest.ContentHash != requirement.Sha256);
        }).ToArray();
    }

    public async Task<AgreementResult> GrantConsentAsync(Guid providerId, ConsentCommand command, CancellationToken ct = default)
    {
        if (command.SubmissionId == Guid.Empty || !command.Consent) return AgreementResult.Required;
        var result = AgreementResult.Success;
        await users.WithProviderLockAsync(providerId, async () =>
        {
            var user = await users.GetBySupabaseUserIdAsync(providerId);
            if (user is null || user.DeletionRequestedAt is not null) throw new UnauthorizedAccessException();
            await journalLock.AcquireAsync(user.Id, ct);
            var existing = await repository.GetSubmissionAsync(user.Id, command.SubmissionId, ct);
            if (existing.Count != 0)
            {
                var same = existing.Count == 1 && existing[0].AgreementKey == AgreementCatalog.JournalProcessing &&
                    existing[0].Action == AgreementAction.Granted && existing[0].Statement == command.Statement &&
                    (existing[0].ConsentId ?? "") == (command.ConsentId ?? "") && (existing[0].Version ?? "") == (command.ConsentVersion ?? "") &&
                    (existing[0].ContentHash ?? "") == (command.ContentHash ?? "");
                result = same ? AgreementResult.Success : AgreementResult.SubmissionIdReused;
                return;
            }
            var current = command.Statement == legal.Consent.Statement && command.ConsentId == legal.Consent.Id &&
                command.ConsentVersion == legal.Consent.Version && command.ContentHash == legal.ConsentFile.Sha256;
            var legacy = AllowLegacy && command.Statement == AgreementCatalog.JournalStatement &&
                string.IsNullOrEmpty(command.ConsentId) && string.IsNullOrEmpty(command.ConsentVersion) && string.IsNullOrEmpty(command.ContentHash);
            if (!current && !legacy) { result = AgreementResult.Outdated; return; }
            repository.AddEvents([new AgreementEvent
            {
                UserId = user.Id, AgreementKey = AgreementCatalog.JournalProcessing, Action = AgreementAction.Granted, Statement = command.Statement, Source = "journalPrompt",
                ConsentId = EmptyToNull(command.ConsentId), Version = EmptyToNull(command.ConsentVersion), ContentHash = EmptyToNull(command.ContentHash),
                OccurredAtUtc = await NextConsentTimeAsync(user.Id, ct), SubmissionId = command.SubmissionId
            }]);
            await repository.SaveChangesAsync(ct);
        }, ct);
        return result;
    }

    public async Task<AgreementResult> WithdrawConsentAsync(Guid providerId, Guid submissionId, CancellationToken ct = default)
    {
        if (submissionId == Guid.Empty) return AgreementResult.Required;
        var result = AgreementResult.Success;
        await users.WithProviderLockAsync(providerId, async () =>
        {
            var user = await users.GetBySupabaseUserIdAsync(providerId);
            if (user is null || user.DeletionRequestedAt is not null) throw new UnauthorizedAccessException();
            await journalLock.AcquireAsync(user.Id, ct);
            var prior = await repository.GetSubmissionAsync(user.Id, submissionId, ct);
            if (prior.Count > 0)
            {
                if (prior.Count != 1 || prior[0].AgreementKey != AgreementCatalog.JournalProcessing || prior[0].Action != AgreementAction.Withdrawn)
                    result = AgreementResult.SubmissionIdReused;
                return;
            }
            await entries.DeleteAllByUserIdAsync(user.Id, ct);
            repository.AddEvents([new AgreementEvent
            {
                UserId = user.Id, AgreementKey = AgreementCatalog.JournalProcessing, Action = AgreementAction.Withdrawn,
                Source = "journalWithdrawal", OccurredAtUtc = await NextConsentTimeAsync(user.Id, ct), SubmissionId = submissionId
            }]);
            await repository.SaveChangesAsync(ct);
        }, ct);
        return result;
    }

    public async Task<AgreementResult> SubmitAsync(Guid providerId, AgreementCommand command, CancellationToken ct = default)
    {
        if (command.SubmissionId == Guid.Empty || command.Items is null || command.Items.Count == 0 ||
            command.Items.Any(x => x is null || !IsSupported(x)) || command.Items.Select(x => x.Key).Distinct().Count() != command.Items.Count)
            return AgreementResult.Outdated;
        var result = AgreementResult.Success;
        await users.WithProviderLockAsync(providerId, async () =>
        {
            var user = await users.GetBySupabaseUserIdAsync(providerId);
            if (user is null || user.DeletionRequestedAt is not null) throw new UnauthorizedAccessException();
            var prior = await repository.GetSubmissionAsync(user.Id, command.SubmissionId, ct);
            if (prior.Count > 0)
            {
                if (prior.Count != command.Items.Count || command.Items.Any(item => !prior.Any(x => x.AgreementKey == item.Key && x.Version == item.Version && (x.ContentHash ?? "") == (item.ContentHash ?? ""))))
                    result = AgreementResult.SubmissionIdReused;
                return;
            }
            var now = DateTime.UtcNow;
            repository.AddEvents(command.Items.Select(item => new AgreementEvent
            {
                UserId = user.Id, AgreementKey = item.Key, Version = item.Version, ContentHash = EmptyToNull(item.ContentHash),
                Action = item.Key == AgreementCatalog.PrivacyPolicy ? AgreementAction.Acknowledged : AgreementAction.Accepted, Source = "agreementPrompt", OccurredAtUtc = now, SubmissionId = command.SubmissionId
            }));
            await repository.SaveChangesAsync(ct);
        }, ct);
        return result;
    }

    private bool IsSupported(AgreementItem item) =>
        GetRequirements().Any(r => r.Key == item.Key && r.Version == item.Version && r.Sha256 == item.ContentHash) ||
        (AllowLegacy && string.IsNullOrEmpty(item.ContentHash) && AgreementCatalog.IsCurrent(item.Key, item.Version));

    private static string? EmptyToNull(string? value) => string.IsNullOrEmpty(value) ? null : value;

    // Called under the journal lock. Preserve event order even across clock skew and PostgreSQL's microsecond precision.
    private async Task<DateTime> NextConsentTimeAsync(Guid userId, CancellationToken ct)
    {
        var events = await repository.GetEventsAsync(userId, ct);
        var previous = events.Where(e => e.AgreementKey == AgreementCatalog.JournalProcessing)
            .Select(e => (DateTime?)e.OccurredAtUtc).Max();
        var now = DateTime.UtcNow;
        return previous.HasValue && now <= previous.Value.AddTicks(10) ? previous.Value.AddTicks(10) : now;
    }
}
