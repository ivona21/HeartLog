namespace HeartLog.BLL.Models.Agreements;

/// <summary>Stable action values stored in agreement evidence.</summary>
public static class AgreementAction
{
    public const string Accepted = "accepted";
    public const string Acknowledged = "acknowledged";
    public const string Granted = "granted";
    public const string Withdrawn = "withdrawn";
}

/// <summary>Stable journal consent status values returned by the API.</summary>
public static class JournalConsentStatus
{
    public const string Granted = "granted";
    public const string Withdrawn = "withdrawn";
    public const string NotGranted = "notGranted";
}
