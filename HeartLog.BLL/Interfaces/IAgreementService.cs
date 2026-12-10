using HeartLog.BLL.Models.Agreements;

namespace HeartLog.BLL.Interfaces;

public interface IAgreementService
{
    IReadOnlyList<LegalRequirement> GetRequirements();
    LegalRelease GetLegalRelease();
    Task<IReadOnlyList<AgreementStatus>> GetStatusAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<AgreementResult> GrantConsentAsync(Guid providerId, ConsentCommand command, CancellationToken cancellationToken = default);
    Task<AgreementResult> WithdrawConsentAsync(Guid providerId, Guid submissionId, CancellationToken cancellationToken = default);
    Task<AgreementResult> SubmitAsync(Guid providerId, AgreementCommand command, CancellationToken cancellationToken = default);
}
