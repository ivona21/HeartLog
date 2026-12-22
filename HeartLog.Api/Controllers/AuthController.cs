using HeartLog.Api.Auth;
using HeartLog.Api.DTOs;
using HeartLog.Api.Mappers;
using HeartLog.Api.Services;
using HeartLog.BLL.Exceptions;
using HeartLog.BLL.Interfaces;
using HeartLog.BLL.Models.Auth;
using HeartLog.BLL.Models.Agreements;
using HeartLog.DAL.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Swashbuckle.AspNetCore.Annotations;

namespace HeartLog.Api.Controllers;

[ApiController]
[Route("api/auth")]
[Produces("application/json")]
[SwaggerTag("Authentication and current-user endpoints.")]
public class AuthController : ControllerBase
{
    private readonly IUserService _userService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IHostEnvironment _environment;
    private readonly IConfiguration _configuration;
    private readonly IRegistrationAgreementService _registrationAgreements;
    private readonly IJournalConsentService _journalConsent;

    public AuthController(
        IUserService userService,
        ICurrentUserService currentUserService,
        IHostEnvironment environment,
        IConfiguration configuration,
        IRegistrationAgreementService registrationAgreements,
        IJournalConsentService journalConsent)
    {
        _userService = userService;
        _currentUserService = currentUserService;
        _environment = environment;
        _configuration = configuration;
        _registrationAgreements = registrationAgreements;
        _journalConsent = journalConsent;
    }

    [AllowAnonymous]
    [HttpPost("register")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(ApiResponse<AuthRegistrationResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(LegalConflictResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(OperationId = "Auth_Register")]
    public async Task<ActionResult<ApiResponse<AuthRegistrationResponseDto>>> Register([FromBody] UserRegisterDto userDto)
    {
        if (userDto.Agreements is null || !userDto.Agreements.TermsAccepted || !userDto.Agreements.PrivacyPolicyAcknowledged)
            return BadRequest(new ErrorResponse { Code = ApiErrorCode.ValidationFailed, Message = "Both decisions are required." });
        var input = userDto.Agreements;
        var decisions = new RegistrationDecisions(input.TermsAccepted, input.PrivacyPolicyAcknowledged,
            input.TermsVersion, input.PrivacyPolicyVersion, input.TermsHash, input.PrivacyPolicyHash);
        if (!_registrationAgreements.Valid(decisions))
            return Conflict(new LegalConflictResponse("legal_content_outdated"));
        var registration = await _registrationAgreements.RegisterAsync(userDto.Email, userDto.Password, decisions);

        return Ok(new ApiResponse<AuthRegistrationResponseDto>(
            Success: true,
            Message: "Registration successful. Please confirm your email before logging in.",
            Data: UserMapper.ToDto(registration)));
    }


    [AllowAnonymous]
    [HttpGet("confirm-email")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(
        OperationId = "Auth_ConfirmEmail",
        Description = "Confirms the email token and redirects to the configured frontend email-confirmation route with status success, expired, or invalid.")]
    public async Task<IActionResult> ConfirmEmail(
        [FromQuery(Name = "token_hash")] string tokenHash,
        [FromQuery] string type)
    {
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return RedirectToEmailConfirmationStatus("invalid");
        }

        if (string.IsNullOrWhiteSpace(type))
        {
            return RedirectToEmailConfirmationStatus("invalid");
        }

        try
        {
            await _userService.ConfirmEmailAsync(tokenHash, type);

            return RedirectToEmailConfirmationStatus("success");
        }
        catch (EmailConfirmationException ex)
        {
            return RedirectToEmailConfirmationStatus(
                ex.Reason == EmailConfirmationFailureReason.Expired
                    ? "expired"
                    : "invalid");
        }
    }

    [AllowAnonymous]
    [HttpPost("resend-confirmation")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(OperationId = "Auth_ResendConfirmation")]
    public async Task<ActionResult<ApiResponse>> ResendConfirmation([FromBody] ResendConfirmationRequestDto request)
    {
        await _userService.ResendConfirmationAsync(request.Email);

        return Ok(new ApiResponse(
            Success: true,
            Message: "If the account is waiting for confirmation, a new confirmation email has been sent."));
    }

    [AllowAnonymous]
    [HttpPost("forgot-password")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(OperationId = "Auth_ForgotPassword")]
    public async Task<ActionResult<ApiResponse>> ForgotPassword([FromBody] ForgotPasswordRequestDto request)
    {
        await _userService.SendPasswordResetAsync(request.Email);

        return Ok(new ApiResponse(
            Success: true,
            Message: "If an account exists for this email, a password reset link has been sent."));
    }

    [Authorize]
    [HttpPost("forgot-password/me")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(
        OperationId = "Auth_ForgotPasswordForCurrentUser",
        Description = "Sends a password reset email to the currently authenticated user's email address.")]
    public async Task<ActionResult<ApiResponse>> ForgotPasswordForCurrentUser()
    {
        var currentUser = await _currentUserService.GetCurrentUserAsync(User);

        await _userService.SendPasswordResetAsync(currentUser.Email);

        return Ok(new ApiResponse(
            Success: true,
            Message: "If an account exists for this email, a password reset link has been sent."));
    }

    [AllowAnonymous]
    [HttpGet("reset-password/confirm")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(
        OperationId = "Auth_ConfirmPasswordReset",
        Description = "Confirms the Supabase recovery token, stores a short-lived HTTP-only recovery cookie, and redirects to the configured frontend reset-password route with status ready, expired, or invalid.")]
    public async Task<IActionResult> ConfirmPasswordReset(
        [FromQuery(Name = "token_hash")] string tokenHash,
        [FromQuery] string type)
    {
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return RedirectToPasswordResetStatus("invalid");
        }

        if (string.IsNullOrWhiteSpace(type))
        {
            return RedirectToPasswordResetStatus("invalid");
        }

        try
        {
            var session = await _userService.ConfirmPasswordResetAsync(tokenHash, type);
            SetPasswordResetCookie(session);

            return RedirectToPasswordResetStatus("ready");
        }
        catch (EmailConfirmationException ex)
        {
            return RedirectToPasswordResetStatus(
                ex.Reason == EmailConfirmationFailureReason.Expired
                    ? "expired"
                    : "invalid");
        }
    }

    [AllowAnonymous]
    [HttpPost("reset-password")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(
        OperationId = "Auth_ResetPassword",
        Description = "Updates the Supabase password using the short-lived HTTP-only recovery cookie, signs out the recovered user's sessions, and clears HeartLog auth cookies. Frontend requests must include credentials.")]
    public async Task<ActionResult<ApiResponse>> ResetPassword([FromBody] ResetPasswordRequestDto request)
    {
        if (!Request.Cookies.TryGetValue(PasswordResetCookie.Name, out var recoveryAccessToken)
            || string.IsNullOrWhiteSpace(recoveryAccessToken))
        {
            throw new UnauthorizedAccessException("Invalid password reset token.");
        }

        await _userService.ResetPasswordAsync(recoveryAccessToken, request.Password);

        Response.Cookies.Delete(
            PasswordResetCookie.Name,
            PasswordResetCookie.CreateDeleteOptions(_environment));

        Response.Cookies.Delete(
            RefreshTokenCookie.Name,
            RefreshTokenCookie.CreateDeleteOptions(_environment));

        return Ok(new ApiResponse(
            Success: true,
            Message: "Password reset successful."));
    }

    [Authorize]
    [HttpPost("change-password")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(
        OperationId = "Auth_ChangePassword",
        Description = "Changes the current authenticated user's Supabase password after validating the current password.")]
    public async Task<ActionResult<ApiResponse>> ChangePassword([FromBody] ChangePasswordRequestDto request)
    {
        var currentUser = await _currentUserService.GetCurrentUserAsync(User);
        var accessToken = GetBearerAccessToken();

        await _userService.ChangePasswordAsync(
            currentUser.Email,
            accessToken,
            request.CurrentPassword,
            request.NewPassword);

        return Ok(new ApiResponse(
            Success: true,
            Message: "Password changed successfully."));
    }
    
    [AllowAnonymous]
    [HttpPost("login")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(ApiResponse<AuthSessionResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(
        OperationId = "Auth_Login",
        Description = "Returns an access token in the response body and sets the HTTP-only heartlog_refresh_token cookie for session refresh.")]
    public async Task<ActionResult<ApiResponse<AuthSessionResponseDto>>> Login([FromBody] UserLoginDto userDto)
    {
        var session = await _userService.LoginUserAsync(userDto.Email, userDto.Password);

        await _registrationAgreements.ConsumeAsync(session, HttpContext.RequestAborted);

        SetRefreshTokenCookie(session);

        return Ok(new ApiResponse<AuthSessionResponseDto>(
            Success: true,
            Message: "Login successful",
            Data: UserMapper.ToDto(session)));
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    [ProducesResponseType(typeof(ApiResponse<AuthSessionResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(
        OperationId = "Auth_Refresh",
        Description = "Reads the HTTP-only heartlog_refresh_token cookie, returns a new access token in the response body, and renews the refresh cookie. Frontend requests must include credentials.")]
    public async Task<ActionResult<ApiResponse<AuthSessionResponseDto>>> Refresh()
    {
        if (!Request.Cookies.TryGetValue(RefreshTokenCookie.Name, out var refreshToken)
            || string.IsNullOrWhiteSpace(refreshToken))
        {
            throw new UnauthorizedAccessException("Invalid refresh token.");
        }

        var session = await _userService.RefreshSessionAsync(refreshToken);

        SetRefreshTokenCookie(session);

        return Ok(new ApiResponse<AuthSessionResponseDto>(
            Success: true,
            Message: "Session refreshed successfully",
            Data: UserMapper.ToDto(session)));
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(
        OperationId = "Auth_Logout",
        Description = "Clears the HTTP-only heartlog_refresh_token cookie. Frontend requests must include credentials.")]
    public ActionResult<ApiResponse> Logout()
    {
        Response.Cookies.Delete(
            RefreshTokenCookie.Name,
            RefreshTokenCookie.CreateDeleteOptions(_environment));

        return Ok(new ApiResponse(
            Success: true,
            Message: "Logout successful"));
    }

    [Authorize]
    [HttpDelete("me")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(OperationId = "Auth_DeleteCurrentUser",
        Description = "Verifies the current password and durably requests permanent account and emotion-data deletion. Access ends immediately; cleanup retries automatically. Include credentials to clear auth cookies.")]
    public async Task<ActionResult<ApiResponse>> DeleteCurrentUser(
        [FromBody, System.ComponentModel.DataAnnotations.Required] DeleteAccountRequestDto request, CancellationToken cancellationToken)
    {
        var providerId = User.FindFirst("sub")?.Value;
        if (!Guid.TryParse(providerId, out var id))
            throw new UnauthorizedAccessException("Authenticated user id was not found.");
        // The service resolves the local user under its lock; repeated pending requests are accepted.
        await _userService.RequestAccountDeletionAsync(id, request.CurrentPassword, cancellationToken);
        Response.Cookies.Delete(RefreshTokenCookie.Name, RefreshTokenCookie.CreateDeleteOptions(_environment));
        Response.Cookies.Delete(PasswordResetCookie.Name, PasswordResetCookie.CreateDeleteOptions(_environment));
        return Accepted(new ApiResponse(Success: true, Message: "Account deletion requested."));
    }

    [Authorize]
    [HttpGet("me")]
    [ProducesResponseType(typeof(ApiResponse<UserMeResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(OperationId = "Auth_GetCurrentUser")]
    public async Task<ActionResult<ApiResponse<UserMeResponseDto>>> GetCurrentUser()
    {
        var currentUser = await _currentUserService.GetCurrentUserAsync(User);
        var response = UserMapper.ToDto(currentUser);
        response.JournalConsent.Status = await _journalConsent.GetStatusAsync(currentUser.Id, HttpContext.RequestAborted);
        return Ok(new ApiResponse<UserMeResponseDto>(
            Success: true,
            Message: "Current user retrieved successfully",
            Data: response));
    }

    [Authorize]
    [HttpGet("confidential")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(OperationId = "Auth_GetConfidential")]
    public async Task<ActionResult<ApiResponse>> GetSomethingConfidential()
    {
        return Ok(new ApiResponse(Success: true, Message: "Something confidential"));
    }

    [HttpGet("ping")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status500InternalServerError)]
    [SwaggerOperation(OperationId = "Auth_Ping")]
    public async Task<ActionResult<ApiResponse>> Ping()
    {
        return Ok(new ApiResponse(Success: true, Message: "Pong"));
    }

    private void SetRefreshTokenCookie(ExternalAuthSession session)
    {
        if (string.IsNullOrWhiteSpace(session.RefreshToken))
        {
            throw new ExternalAuthException("Authentication provider did not return a refresh token.");
        }

        Response.Cookies.Append(
            RefreshTokenCookie.Name,
            session.RefreshToken,
            RefreshTokenCookie.CreateOptions(_environment));
    }

    private string GetBearerAccessToken()
    {
        var authorization = Request.Headers["Authorization"].ToString();
        const string bearerPrefix = "Bearer ";

        if (!authorization.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Invalid access token.");
        }

        var accessToken = authorization[bearerPrefix.Length..].Trim();
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new UnauthorizedAccessException("Invalid access token.");
        }

        return accessToken;
    }

    private void SetPasswordResetCookie(ExternalAuthSession session)
    {
        if (string.IsNullOrWhiteSpace(session.AccessToken))
        {
            throw new ExternalAuthException("Authentication provider did not return a password reset token.");
        }

        Response.Cookies.Append(
            PasswordResetCookie.Name,
            session.AccessToken,
            PasswordResetCookie.CreateOptions(_environment));
    }

    private RedirectResult RedirectToEmailConfirmationStatus(string status)
    {
        var frontendBaseUrl = _configuration["Frontend:BaseUrl"]
                              ?? throw new InvalidOperationException("Frontend base URL is missing.");
        var redirectUrl = $"{frontendBaseUrl.TrimEnd('/')}/email-confirmation";

        var separator = redirectUrl.Contains('?') ? '&' : '?';
        return Redirect($"{redirectUrl}{separator}status={Uri.EscapeDataString(status)}");
    }

    private RedirectResult RedirectToPasswordResetStatus(string status)
    {
        var frontendBaseUrl = _configuration["Frontend:BaseUrl"]
                              ?? throw new InvalidOperationException("Frontend base URL is missing.");
        var redirectUrl = $"{frontendBaseUrl.TrimEnd('/')}/reset-password";

        var separator = redirectUrl.Contains('?') ? '&' : '?';
        return Redirect($"{redirectUrl}{separator}status={Uri.EscapeDataString(status)}");
    }
}
