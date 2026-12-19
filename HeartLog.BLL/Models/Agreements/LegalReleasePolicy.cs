namespace HeartLog.BLL.Models.Agreements;

public static class LegalReleasePolicy
{
    public static bool RequiresPublication(bool isDevelopment, string? isPullRequest, string? legalReleaseMode) =>
        !isDevelopment && !(string.Equals(isPullRequest, "true", StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(legalReleaseMode, "development", StringComparison.OrdinalIgnoreCase));
}
