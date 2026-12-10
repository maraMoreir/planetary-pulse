using Microsoft.AspNetCore.Diagnostics;
using PlanetaryPulse.Domain;

namespace PlanetaryPulse.Api;

internal sealed class DomainExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not DomainException domainException)
            return false;

        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails =
            {
                Title = "Regra de domínio violada",
                Detail = domainException.Message,
                Status = StatusCodes.Status400BadRequest,
            },
        });
    }
}
