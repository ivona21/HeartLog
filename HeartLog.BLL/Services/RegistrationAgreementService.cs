using System.Security.Cryptography;
using System.Text;
using HeartLog.BLL.Interfaces;
using HeartLog.BLL.Models.Agreements;
using HeartLog.BLL.Models.Auth;
using HeartLog.DAL.Interfaces;
using HeartLog.DAL.Models;
using Microsoft.Extensions.Options;

namespace HeartLog.BLL.Services;

public sealed class RegistrationAgreementService(
    IAgreementRepository agreementsRepository, IExternalAuthService provider, IUserRepository users, LegalRelease legal, IOptions<LegalSettings> options) : IRegistrationAgreementService
{
    public bool Valid(RegistrationDecisions? a) => a is not null &&
        a.TermsAccepted && a.PrivacyPolicyAcknowledged &&
        ((a.TermsVersion == legal.Terms.Version && a.TermsHash == legal.Terms.Sha256 &&
          a.PrivacyPolicyVersion == legal.Privacy.Version && a.PrivacyPolicyHash == legal.Privacy.Sha256) ||
         (options.Value.AllowLegacyClients &&
          a.TermsVersion == AgreementCatalog.TermsVersion && a.PrivacyPolicyVersion == AgreementCatalog.PrivacyPolicyVersion &&
          string.IsNullOrEmpty(a.TermsHash) && string.IsNullOrEmpty(a.PrivacyPolicyHash)));

    public async Task<ExternalAuthRegistrationResult> RegisterAsync(string email, string password, RegistrationDecisions agreements)
    {
        if (!Valid(agreements)) throw new ArgumentException("Both decisions and supported legal content are required.", nameof(agreements));
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var now = DateTime.UtcNow;
        await agreementsRepository.DeleteExpiredIntentsAsync(now);
        var intent = new RegistrationIntent
        {
            TokenHash = Hash(token), TermsVersion = agreements.TermsVersion,
            PrivacyPolicyVersion = agreements.PrivacyPolicyVersion,
            TermsHash = string.IsNullOrEmpty(agreements.TermsHash) ? null : agreements.TermsHash,
            PrivacyPolicyHash = string.IsNullOrEmpty(agreements.PrivacyPolicyHash) ? null : agreements.PrivacyPolicyHash,
            SubmittedAtUtc = now, ExpiresAtUtc = now.AddDays(7)
        };
        agreementsRepository.AddIntent(intent);
        await agreementsRepository.SaveChangesAsync();
        var registration = await provider.RegisterWithIntentAsync(email, password, token);
        intent.ProviderUserId = registration.ProviderUserId;
        await agreementsRepository.SaveChangesAsync();
        return registration;
    }

    public async Task ConsumeAsync(ExternalAuthSession session, CancellationToken cancellationToken)
    {
        var token = await provider.GetRegistrationIntentAsync(session.AccessToken, session.User.ProviderUserId, cancellationToken);
        if (token is null || token.Length != 64 || !token.All(Uri.IsHexDigit)) return;
        var hash = Hash(token);
        await users.WithProviderLockAsync(session.User.ProviderUserId, async () =>
        {
            var user = await users.GetBySupabaseUserIdAsync(session.User.ProviderUserId);
            if (user is null || user.DeletionRequestedAt is not null) return;
            var now = DateTime.UtcNow;
            var intent = await agreementsRepository.GetIntentAsync(hash, cancellationToken);
            if (intent is null || intent.ProviderUserId != session.User.ProviderUserId || intent.ConsumedAtUtc is not null || intent.ExpiresAtUtc <= now) return;
            // Lock the intent row independently of the provider lock, so a copied token cannot be consumed twice.
            if (!await agreementsRepository.TryConsumeIntentAsync(intent.Id, now, cancellationToken)) return;
            agreementsRepository.AddEvents(new[]
            {
                Create(AgreementCatalog.Terms, intent.TermsVersion, intent.TermsHash, AgreementAction.Accepted),
                Create(AgreementCatalog.PrivacyPolicy, intent.PrivacyPolicyVersion, intent.PrivacyPolicyHash, AgreementAction.Acknowledged)
            });
            await agreementsRepository.SaveChangesAsync(cancellationToken);
            AgreementEvent Create(string key, string version, string? hash, string action) => new()
            {
                UserId = user.Id, AgreementKey = key, Version = version, ContentHash = hash, Action = action,
                Source = "registration", OccurredAtUtc = intent.SubmittedAtUtc, SubmissionId = intent.Id
            };
        }, cancellationToken);
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
