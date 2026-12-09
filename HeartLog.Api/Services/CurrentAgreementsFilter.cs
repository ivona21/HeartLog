using HeartLog.BLL.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HeartLog.Api.Services;

public sealed class CurrentAgreementsFilter(IAgreementService agreements, ICurrentUserService users) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var cancellationToken = context.HttpContext.RequestAborted;
        var user = await users.GetCurrentUserAsync(context.HttpContext.User, cancellationToken);
        var status = await agreements.GetStatusAsync(user.Id, cancellationToken);
        if (status.Any(item => item.ActionRequired))
        {
            context.Result = new ObjectResult(new { code = "agreements_required", message = "Please review the current Terms and Privacy Policy." })
            { StatusCode = StatusCodes.Status403Forbidden };
            return;
        }

        await next();
    }
}
