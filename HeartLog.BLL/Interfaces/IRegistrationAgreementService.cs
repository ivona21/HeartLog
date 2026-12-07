using HeartLog.BLL.Models.Agreements;
using HeartLog.BLL.Models.Auth;

namespace HeartLog.BLL.Interfaces;

public interface IRegistrationAgreementService
{
    bool Valid(RegistrationDecisions? decisions);
    Task<ExternalAuthRegistrationResult> RegisterAsync(string email, string password, RegistrationDecisions decisions);
    Task ConsumeAsync(ExternalAuthSession session, CancellationToken cancellationToken = default);
}
