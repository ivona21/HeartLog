namespace HeartLog.BLL.Models.Agreements;

public sealed record RegistrationDecisions(bool TermsAccepted, bool PrivacyPolicyAcknowledged, string TermsVersion, string PrivacyPolicyVersion, string TermsHash, string PrivacyPolicyHash);
public sealed record AgreementItem(string Key, string Version, string ContentHash);
public sealed record LegalRequirement(string Key, string Version, string Sha256, string Url, string Statement);
public sealed record AgreementCommand(Guid SubmissionId, IReadOnlyList<AgreementItem> Items);
public sealed record ConsentCommand(Guid SubmissionId, bool Consent, string? Statement, string? ConsentId, string? ConsentVersion, string? ContentHash);
public sealed record AgreementStatus(string Key, string Version, string Sha256, string Url, string Statement, string? AcceptedVersion, string? Action, bool ActionRequired);
public enum AgreementResult { Success, Required, Outdated, SubmissionIdReused }
public sealed class LegalSettings { public bool AllowLegacyClients { get; set; } }
