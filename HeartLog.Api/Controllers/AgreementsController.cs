using HeartLog.BLL.Interfaces;
using HeartLog.BLL.Models.Agreements;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;

namespace HeartLog.Api.Controllers;

[ApiController]
[Route("api/agreements")]
public class AgreementsController(IAgreementService agreements, ICurrentUserService currentUser) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("requirements")]
    [ProducesResponseType(typeof(IReadOnlyList<CurrentLegalRequirement>), StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "Agreements_GetRequirements")]
    public ActionResult<IReadOnlyList<CurrentLegalRequirement>> GetRequirements() =>
        Ok(agreements.GetRequirements().Select(r => new CurrentLegalRequirement(r.Key, r.Version, r.Sha256, r.Url, r.Statement)).ToArray());

    [AllowAnonymous]
    [HttpGet("journal-consent/statement")]
    [SwaggerOperation(OperationId = "Agreements_GetJournalConsentStatement")]
    public ActionResult<JournalConsentStatement> GetJournalConsentStatement()
    {
        var legal = agreements.GetLegalRelease();
        return Ok(new JournalConsentStatement(legal.Consent.Id, legal.Consent.Version, legal.ConsentFile.Sha256,
            legal.Consent.CheckboxLabel, legal.Consent.Statement, legal.Consent.Explanation, legal.Consent.Withdrawal));
    }

    [Authorize]
    [HttpPost("journal-consent")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(LegalConflictResponse), StatusCodes.Status409Conflict)]
    [SwaggerOperation(OperationId = "Agreements_GrantJournalConsent")]
    public async Task<IActionResult> GrantJournalConsent([FromBody] JournalConsentSubmission submission, CancellationToken cancellationToken)
    {
        if (submission.SubmissionId == Guid.Empty || !submission.JournalProcessingConsent)
            return BadRequest(new { code = "journal_consent_required" });
        var user = await currentUser.GetCurrentUserAsync(User, cancellationToken);
        if (user.SupabaseUserId is not Guid providerId) return Unauthorized();
        var result = await agreements.GrantConsentAsync(providerId,
            new ConsentCommand(submission.SubmissionId, submission.JournalProcessingConsent, submission.Statement,
                submission.ConsentId, submission.ConsentVersion, submission.ContentHash), cancellationToken);
        return ToResponse(result);
    }

    [Authorize]
    [HttpPost("journal-consent/withdraw")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(LegalConflictResponse), StatusCodes.Status409Conflict)]
    [SwaggerOperation(OperationId = "Agreements_WithdrawJournalConsent")]
    public async Task<IActionResult> WithdrawJournalConsent([FromBody] JournalConsentWithdrawal submission, CancellationToken cancellationToken)
    {
        if (submission.SubmissionId == Guid.Empty) return BadRequest(new { code = "submission_id_required" });
        var user = await currentUser.GetCurrentUserAsync(User, cancellationToken);
        if (user.SupabaseUserId is not Guid providerId) return Unauthorized();
        return ToResponse(await agreements.WithdrawConsentAsync(providerId, submission.SubmissionId, cancellationToken));
    }

    [Authorize]
    [HttpGet("me")]
    [SwaggerOperation(OperationId = "Agreements_GetMine")]
    public async Task<IActionResult> GetMine(CancellationToken cancellationToken)
    {
        var user = await currentUser.GetCurrentUserAsync(User, cancellationToken);
        return Ok(await agreements.GetStatusAsync(user.Id, cancellationToken));
    }

    [Authorize]
    [HttpPost("me")]
    [ProducesResponseType(typeof(LegalConflictResponse), StatusCodes.Status409Conflict)]
    [SwaggerOperation(OperationId = "Agreements_Submit")]
    public async Task<IActionResult> Accept([FromBody] AgreementSubmission submission, CancellationToken cancellationToken)
    {
        if (submission.SubmissionId == Guid.Empty || submission.Items is null || submission.Items.Count == 0 || submission.Items.Any(x => x is null))
            return Conflict(new LegalConflictResponse("legal_content_outdated"));
        var user = await currentUser.GetCurrentUserAsync(User, cancellationToken);
        if (user.SupabaseUserId is not Guid providerId) return Unauthorized();
        var result = await agreements.SubmitAsync(providerId,
            new AgreementCommand(submission.SubmissionId, submission.Items.Select(x => new AgreementItem(x.Key, x.Version, x.ContentHash)).ToArray()), cancellationToken);
        return ToResponse(result);
    }

    private IActionResult ToResponse(AgreementResult result) => result switch
    {
        AgreementResult.Success => NoContent(),
        AgreementResult.Required => BadRequest(new { code = "journal_consent_required" }),
        AgreementResult.SubmissionIdReused => Conflict(new LegalConflictResponse("submission_id_reused")),
        _ => Conflict(new LegalConflictResponse("legal_content_outdated"))
    };
}

public sealed class AgreementSubmission
{
    public Guid SubmissionId { get; set; }
    public List<AgreementSubmissionItem> Items { get; set; } = [];
}

public sealed class AgreementSubmissionItem
{
    public string Key { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
}

public sealed record CurrentLegalRequirement(string Key, string Version, string Sha256, string Url, string Statement);
public sealed record LegalConflictResponse(string Code);
public sealed record JournalConsentStatement(string ConsentId, string ConsentVersion, string ContentHash,
    string CheckboxLabel, string Statement, string Explanation, string Withdrawal);

public sealed class JournalConsentSubmission
{
    public Guid SubmissionId { get; set; }
    public bool JournalProcessingConsent { get; set; }
    public string? Statement { get; set; }
    public string? ConsentId { get; set; }
    public string? ConsentVersion { get; set; }
    public string? ContentHash { get; set; }
}

public sealed class JournalConsentWithdrawal
{
    public Guid SubmissionId { get; set; }
}
