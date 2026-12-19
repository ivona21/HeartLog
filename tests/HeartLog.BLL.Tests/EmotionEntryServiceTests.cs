using HeartLog.BLL.Models.Agreements;
using HeartLog.BLL.Exceptions;
using HeartLog.BLL.Services.Encryption;
using HeartLog.DAL.Interfaces;
using HeartLog.DAL.Models;
using HeartLog.BLL.Interfaces;

namespace HeartLog.BLL.Tests;

public sealed class EmotionEntryServiceTests
{
    public static TheoryData<string[], string, string> InvalidSelections => new()
    {
        { [], "joy", "At least one emotion must be selected." },
        { [" "], "joy", "Emotion keys cannot be empty." },
        { ["joy", " joy "], "joy", "Duplicate emotion keys are not allowed." },
        { ["joy"], " ", "A primary emotion key is required." },
        { ["joy"], "calm", "Primary emotion key must be one of the selected emotions." },
        { ["unknown"], "unknown", "One or more selected emotions do not exist or are inactive." },
        { ["inactive"], "inactive", "One or more selected emotions do not exist or are inactive." },
        { ["JOY"], "JOY", "One or more selected emotions do not exist or are inactive." }
    };

    [Theory]
    [MemberData(nameof(InvalidSelections))]
    public async Task InvalidSelection_DoesNotWrite_OnCreateOrUpdate(string[] keys, string primary, string message)
    {
        var repository = new Entries();
        var service = Service(repository);
        var owner = Guid.NewGuid();
        var original = await service.CreateEmotionEntryAsync(owner, ["joy"], "joy", "original", null);
        var ciphertext = repository.Row!.EncryptedEmotions;
        foreach (var update in new[] { false, true })
        {
            var error = await Assert.ThrowsAsync<InvalidEmotionEntryException>(() => update
                ? service.UpdateEmotionEntryAsync(owner, original.EntryId, keys, primary, "changed", null)
                : service.CreateEmotionEntryAsync(owner, keys, primary, "changed", null));
            Assert.Equal(message, error.Message);
            Assert.Equal(1, repository.Saves);
            Assert.Same(ciphertext, repository.Row.EncryptedEmotions);
            Assert.Equal("original", Assert.Single(await service.GetAllByUserAsync(owner)).Comment);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Synthetic čćž\nnotes")]
    public async Task Notes_AreOptionalAndPreserved_AndKeysAreTrimmed(string? note)
    {
        var repository = new Entries();
        var service = Service(repository);
        var owner = Guid.NewGuid();
        var before = DateTime.UtcNow;
        var created = await service.CreateEmotionEntryAsync(owner, [" joy "], " joy ", note, null);
        Assert.Equal(owner, repository.Row!.UserId);
        Assert.InRange(created.OccurredAt, before, DateTime.UtcNow);
        Assert.Equal("joy", Assert.Single(created.SelectedEmotions).EmotionKey);
        Assert.Equal(note, Assert.Single(await service.GetAllByUserAsync(owner)).Comment);
        var updated = await service.UpdateEmotionEntryAsync(owner, created.EntryId, ["joy"], "joy", null, null);
        Assert.Null(updated.Comment);
        Assert.Equal(created.OccurredAt, updated.OccurredAt);
        Assert.Equal(created.CreatedAt, updated.CreatedAt);
    }

    [Fact]
    public async Task MissingEntry_AndEmptyIdentity_DoNotWrite()
    {
        var repository = new Entries();
        var service = Service(repository);
        var owner = Guid.NewGuid();
        var id = Guid.NewGuid();
        await Assert.ThrowsAsync<EmotionEntryNotFoundException>(() => service.UpdateEmotionEntryAsync(owner, id, ["joy"], "joy", null, null));
        await Assert.ThrowsAsync<EmotionEntryNotFoundException>(() => service.DeleteEmotionEntryAsync(owner, id));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CreateEmotionEntryAsync(Guid.Empty, ["joy"], "joy", null, null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.UpdateEmotionEntryAsync(Guid.Empty, id, ["joy"], "joy", null, null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.DeleteEmotionEntryAsync(Guid.Empty, id));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetAllByUserAsync(Guid.Empty));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetSummaryAsync(Guid.Empty));
        Assert.Equal(0, repository.Saves);
    }

    private static EmotionEntryService Service(Entries entries) => new(new Emotions(), entries,
        new EntryEncryption("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8="), new Consent("granted"), new Agreements(false), new JournalLock());

    [Theory]
    [InlineData("notGranted")]
    [InlineData("withdrawn")]
    public async Task JournalOperationsRequireConsentEvenWithoutHttpFilter(string status)
    {
        var entries = new Entries();
        var service = new EmotionEntryService(new Emotions(), entries,
            new EntryEncryption("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8="), new Consent(status), new Agreements(false), new JournalLock());
        var owner = Guid.NewGuid();
        var id = Guid.NewGuid();
        Assert.Empty(await service.GetAllByUserAsync(owner));
        await Assert.ThrowsAsync<JournalConsentRequiredException>(() => service.GetSummaryAsync(owner));
        await Assert.ThrowsAsync<JournalConsentRequiredException>(() => service.CreateEmotionEntryAsync(owner, ["joy"], "joy", null, null));
        await Assert.ThrowsAsync<JournalConsentRequiredException>(() => service.UpdateEmotionEntryAsync(owner, id, ["joy"], "joy", null, null));
        await Assert.ThrowsAsync<JournalConsentRequiredException>(() => service.DeleteEmotionEntryAsync(owner, id));
        Assert.Equal(0, entries.Saves);
    }

    [Fact]
    public async Task ListWithoutConsentChecksOnlyOwnersEntryExistence()
    {
        var owner = Guid.NewGuid();
        var entries = new Entries { Row = new EmotionEntry { UserId = Guid.NewGuid() } };
        var service = new EmotionEntryService(new Emotions(), entries,
            new EntryEncryption("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8="), new Consent("withdrawn"), new Agreements(false), new JournalLock());
        Assert.Empty(await service.GetAllByUserAsync(owner));
        entries.Row.UserId = owner;
        await Assert.ThrowsAsync<JournalConsentRequiredException>(() => service.GetAllByUserAsync(owner));
        Assert.Equal(0, entries.ListReads);
    }

    [Fact]
    public async Task JournalOperationsRequireCurrentAgreementsWithoutHttp()
    {
        var entries = new Entries();
        var service = new EmotionEntryService(new Emotions(), entries,
            new EntryEncryption("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8="), new Consent("granted"), new Agreements(true), new JournalLock());
        var owner = Guid.NewGuid();
        var id = Guid.NewGuid();
        await Assert.ThrowsAsync<AgreementsRequiredException>(() => service.GetAllByUserAsync(owner));
        await Assert.ThrowsAsync<AgreementsRequiredException>(() => service.GetSummaryAsync(owner));
        await Assert.ThrowsAsync<AgreementsRequiredException>(() => service.CreateEmotionEntryAsync(owner, ["joy"], "joy", null, null));
        await Assert.ThrowsAsync<AgreementsRequiredException>(() => service.UpdateEmotionEntryAsync(owner, id, ["joy"], "joy", null, null));
        await Assert.ThrowsAsync<AgreementsRequiredException>(() => service.DeleteEmotionEntryAsync(owner, id));
        Assert.Equal(0, entries.Saves);
    }

    private sealed class Agreements(bool required) : IAgreementService
    {
        public Task<IReadOnlyList<AgreementStatus>> GetStatusAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AgreementStatus>>([new AgreementStatus("terms", "v1", "hash", "url", "statement", null, null, required)]);
        public IReadOnlyList<LegalRequirement> GetRequirements() => throw new NotSupportedException();
        public LegalRelease GetLegalRelease() => throw new NotSupportedException();
        public Task<AgreementResult> GrantConsentAsync(Guid providerId, ConsentCommand command, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AgreementResult> WithdrawConsentAsync(Guid providerId, Guid submissionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AgreementResult> SubmitAsync(Guid providerId, AgreementCommand command, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class JournalLock : IJournalLock
    {
        public Task AcquireAsync(Guid userId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WithLockAsync(Guid userId, Func<Task> action, CancellationToken cancellationToken = default) => action();
    }

    private sealed class Consent(string status) : IJournalConsentService
    {
        public Task<string> GetStatusAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(status);
    }

    private sealed class Emotions : IEmotionsRepository
    {
        private readonly Emotion _joy = new() { Id = Guid.NewGuid(), Key = "joy" };
        private readonly Emotion _inactive = new() { Id = Guid.NewGuid(), Key = "inactive", IsActive = false };
        public Task<List<Emotion>> GetActiveByKeysAsync(IEnumerable<string> keys) => Task.FromResult(new[] { _joy, _inactive }.Where(e => e.IsActive && keys.Contains(e.Key)).ToList());
        public Task<List<Emotion>> GetByIdsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default) => Task.FromResult(new List<Emotion> { _joy });
        public Task<List<Emotion>> GetAllWithTranslationsAsync(string locale) => throw new NotSupportedException();
    }

    private sealed class Entries : IEmotionEntriesRepository
    {
        public Task<bool> ExistsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(Row?.UserId == userId);
        public Task<int> DeleteAllByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public EmotionEntry? Row;
        public int Saves;
        public int ListReads;
        public Task AddAsync(EmotionEntry entry, CancellationToken cancellationToken = default) { Row = entry; return Task.CompletedTask; }
        public Task SaveChangesAsync(CancellationToken cancellationToken = default) { Saves++; return Task.CompletedTask; }
        public Task<EmotionEntry?> GetByIdAndUserIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(Row?.Id == id && Row.UserId == userId ? Row : null);
        public Task<List<EmotionEntry>> GetAllByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) { ListReads++; return Task.FromResult(Row is not null && Row.UserId == userId ? new List<EmotionEntry> { Row } : []); }
        public Task<bool> DeleteByIdAndUserIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<int> CountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DateTime?> GetLatestOccurredAtByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
