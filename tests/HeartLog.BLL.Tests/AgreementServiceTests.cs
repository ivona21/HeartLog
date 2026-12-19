using HeartLog.BLL.Models.Agreements;
using HeartLog.BLL.Services;
using Microsoft.Extensions.Options;

namespace HeartLog.BLL.Tests;

public sealed class AgreementServiceTests
{
    private static readonly LegalRelease Legal = new("release", "en", "published",
        new LegalFile("v1", "terms", new string('a', 64), "terms"),
        new LegalFile("v2", "privacy", new string('b', 64), "privacy"),
        new LegalFile("v3", "consent", new string('c', 64), "consent"),
        new LegalConsent("id", "v3", "label", "statement", "explanation", "withdrawal"));

    [Fact]
    public async Task RegistrationRequiresBothDecisionsAndExactSelectedVersionsAndHashes()
    {
        var service = new RegistrationAgreementService(null!, null!, null!, Legal, Options.Create(new LegalSettings()));
        var valid = new RegistrationDecisions(true, true, "v1", "v2", new string('a', 64), new string('b', 64));
        Assert.True(service.Valid(valid));
        Assert.False(service.Valid(valid with { TermsAccepted = false }));
        Assert.False(service.Valid(valid with { PrivacyPolicyVersion = "unknown" }));
        Assert.False(service.Valid(valid with { TermsHash = new string('0', 64) }));
        await Assert.ThrowsAsync<ArgumentException>(() => service.RegisterAsync("synthetic@example.invalid", "password", valid with { TermsAccepted = false }));
    }

    [Fact]
    public async Task UnsupportedSubmissionIsRejectedWithoutAccessingPersistence()
    {
        var service = new AgreementService(null!, null!, Legal, Options.Create(new LegalSettings()), null!, null!);
        var result = await service.SubmitAsync(Guid.NewGuid(), new AgreementCommand(Guid.NewGuid(),
            [new AgreementItem(AgreementCatalog.Terms, "v1", new string('0', 64))]));
        Assert.Equal(AgreementResult.Outdated, result);
        Assert.Equal(AgreementResult.Required, await service.GrantConsentAsync(Guid.NewGuid(),
            new ConsentCommand(Guid.NewGuid(), false, null, null, null, null)));
    }
}
