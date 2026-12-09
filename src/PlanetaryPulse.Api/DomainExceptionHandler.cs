using Microsoft.AspNetCore.Diagnostics;
using PlanetaryPulse.Domain;

namespace PlanetaryPulse.Api;

/// <summary>Regra de domínio violada que escapou da validação de entrada → 400 com ProblemDetails.</summary>
internal sealed class DomainExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not DomainException domain) return false;

        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails = { Title = "Regra de domínio violada", Detail = domain.Message, Status = StatusCodes.Status400BadRequest },
        });
    }
}
