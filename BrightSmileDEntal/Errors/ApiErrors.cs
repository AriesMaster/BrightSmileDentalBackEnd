using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BrightSmileDEntal.Errors;

internal static class ApiErrors
{
    internal static string TraceId(HttpContext context) =>
        Activity.Current?.Id ?? context.TraceIdentifier;

    internal static (string Code, string Message) Describe(int status) => status switch
    {
        400 => ("INVALID_REQUEST", "The request is invalid."),
        401 => ("UNAUTHENTICATED", "Authentication is required."),
        403 => ("FORBIDDEN", "You do not have permission to perform this operation."),
        404 => ("NOT_FOUND", "The requested resource was not found."),
        405 => ("METHOD_NOT_ALLOWED", "The HTTP method is not allowed."),
        409 => ("CONFLICT", "The request conflicts with the current resource state."),
        415 => ("UNSUPPORTED_MEDIA_TYPE", "The request media type is not supported."),
        429 => ("RATE_LIMITED", "Too many requests. Please try again later."),
        >= 500 => ("INTERNAL_ERROR", "An unexpected server error occurred. Please try again later."),
        _ => ("REQUEST_FAILED", "The request could not be completed.")
    };

    internal static Task WriteAsync(HttpContext context, int status, CancellationToken cancellationToken)
    {
        var (code, message) = Describe(status);
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new
        {
            status, code, message, traceId = TraceId(context)
        }, cancellationToken);
    }
}

internal sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception,
        CancellationToken cancellationToken)
    {
        // A bad request raised by the HTTP stack is not an internal application failure.
        if (exception is BadHttpRequestException badRequest)
        {
            await ApiErrors.WriteAsync(context, badRequest.StatusCode, cancellationToken);
            return true;
        }

        // Keep exception details in server logs; never return them to clients.
        logger.LogError(exception, "Unhandled request error. TraceId: {TraceId}", ApiErrors.TraceId(context));
        await ApiErrors.WriteAsync(context, StatusCodes.Status500InternalServerError, cancellationToken);
        return true;
    }
}

// Add metadata without replacing the existing ProblemDetails validation errors.
// In particular, do not introduce a generic message ahead of field-level errors.
internal sealed class ApiProblemMetadataFilter : IAlwaysRunResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not ObjectResult { Value: ProblemDetails problem }) return;
        var status = problem.Status ?? ((ObjectResult)context.Result).StatusCode ?? 400;
        if (status < 400) return;
        problem.Extensions.TryAdd("code", ApiErrors.Describe(status).Code);
        problem.Extensions.TryAdd("traceId", ApiErrors.TraceId(context.HttpContext));
    }

    public void OnResultExecuted(ResultExecutedContext context) { }
}
