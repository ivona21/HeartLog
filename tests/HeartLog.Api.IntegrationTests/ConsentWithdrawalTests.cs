using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using HeartLog.Api.DTOs;

namespace HeartLog.Api.IntegrationTests;

[Trait("Category", "PostgreSQL")]
public sealed class ConsentWithdrawalTests
{
    [PostgresFact]
    public async Task WithdrawalDeletesOnlyOwnersEntriesAndOldRetryCannotDeleteNewEntries()
    {
        await using var provider = await ScriptedSupabase.StartAsync();
        await using var host = await PostgresTestHost.CreateAsync();
        await host.StartAsync(provider.Configure);
        using var owner = host.Client(PostgresTestHost.Owner);
        using var other = host.Client(PostgresTestHost.Other);
        var entry = new CreateEmotionEntryRequest { EmotionKeys = ["test-joy"], PrimaryEmotionKey = "test-joy" };
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync("/api/emotion-entries", entry)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.PostAsJsonAsync("/api/emotion-entries", entry)).StatusCode);
        var withdrawal = new { submissionId = Guid.NewGuid() };
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync("/api/agreements/journal-consent/withdraw", withdrawal)).StatusCode);
        Assert.Equal(0L, await host.ScalarAsync("SELECT count(*) FROM \"EmotionEntries\" WHERE \"UserId\"=@user", ("user", PostgresTestHost.Owner)));
        Assert.Equal(1L, await host.ScalarAsync("SELECT count(*) FROM \"EmotionEntries\" WHERE \"UserId\"=@user", ("user", PostgresTestHost.Other)));
        var me = await owner.GetFromJsonAsync<JsonObject>("/api/auth/me");
        Assert.Equal("withdrawn", me!["data"]!["journalConsent"]!["status"]!.GetValue<string>());
        var empty = await owner.GetFromJsonAsync<ApiResponse<List<EmotionEntryResponse>>>("/api/emotion-entries");
        Assert.Empty(empty!.Data!);
        var legal = PostgresTestHost.Legal;
        var grant = new { submissionId = Guid.NewGuid(), journalProcessingConsent = true, statement = legal.Consent.Statement,
            consentId = legal.Consent.Id, consentVersion = legal.Consent.Version, contentHash = legal.ConsentFile.Sha256 };
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync("/api/agreements/journal-consent", grant)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync("/api/emotion-entries", entry)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync("/api/agreements/journal-consent/withdraw", withdrawal)).StatusCode);
        Assert.Equal(1L, await host.ScalarAsync("SELECT count(*) FROM \"EmotionEntries\" WHERE \"UserId\"=@user", ("user", PostgresTestHost.Owner)));
        Assert.Equal(1L, await host.ScalarAsync("SELECT count(*) FROM \"AgreementEvents\" WHERE \"SubmissionId\"=@id", ("id", withdrawal.submissionId)));
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync("/api/agreements/journal-consent/withdraw", new { grant.submissionId })).StatusCode);
    }

    [PostgresFact]
    public async Task FailureToRecordWithdrawalRollsBackDeletion()
    {
        await using var host = await PostgresTestHost.CreateAsync();
        await host.StartAsync();
        using var owner = host.Client(PostgresTestHost.Owner);
        var entry = new CreateEmotionEntryRequest { EmotionKeys = ["test-joy"], PrimaryEmotionKey = "test-joy" };
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync("/api/emotion-entries", entry)).StatusCode);
        await host.ScalarAsync("ALTER TABLE \"AgreementEvents\" ADD CONSTRAINT reject_withdrawal CHECK (\"Action\" <> 'withdrawn')");
        Assert.Equal(HttpStatusCode.InternalServerError, (await owner.PostAsJsonAsync("/api/agreements/journal-consent/withdraw", new { submissionId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(1L, await host.ScalarAsync("SELECT count(*) FROM \"EmotionEntries\" WHERE \"UserId\"=@user", ("user", PostgresTestHost.Owner)));
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/emotion-entries")).StatusCode);
    }

    [PostgresFact]
    public async Task ConcurrentSaveAndWithdrawalNeverLeaveEntryAfterWithdrawal()
    {
        await using var host = await PostgresTestHost.CreateAsync();
        await host.StartAsync();
        using var owner = host.Client(PostgresTestHost.Owner);
        var entry = new CreateEmotionEntryRequest { EmotionKeys = ["test-joy"], PrimaryEmotionKey = "test-joy" };
        var save = owner.PostAsJsonAsync("/api/emotion-entries", entry);
        var withdraw = owner.PostAsJsonAsync("/api/agreements/journal-consent/withdraw", new { submissionId = Guid.NewGuid() });
        using var saved = await save;
        using var withdrawn = await withdraw;
        Assert.Contains(saved.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Forbidden });
        Assert.Equal(HttpStatusCode.NoContent, withdrawn.StatusCode);
        Assert.Equal(0L, await host.ScalarAsync("SELECT count(*) FROM \"EmotionEntries\" WHERE \"UserId\"=@user", ("user", PostgresTestHost.Owner)));
    }
}
