using HeartLog.BLL.Interfaces;
using HeartLog.BLL.Models.Agreements;
using HeartLog.DAL.Interfaces;

namespace HeartLog.BLL.Services;

public sealed class JournalConsentService(IAgreementRepository repository) : IJournalConsentService
{
    public async Task<string> GetStatusAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var action = await repository.GetLatestActionAsync(userId, AgreementCatalog.JournalProcessing, cancellationToken);
        return action switch { AgreementAction.Granted => JournalConsentStatus.Granted, AgreementAction.Withdrawn => JournalConsentStatus.Withdrawn, _ => JournalConsentStatus.NotGranted };
    }
}
