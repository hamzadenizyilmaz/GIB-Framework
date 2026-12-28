using GIBFramework.Infrastructure.GibPortal;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Middleware;

public sealed partial class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    internal static (int Status, string Code, IReadOnlyList<string> Details) Map(Exception ex) => ex switch
    {
        ValidationFailedException v => (StatusCodes.Status422UnprocessableEntity, v.Code, v.Details),
        DomainException d => (StatusCodes.Status422UnprocessableEntity, d.Code, (IReadOnlyList<string>)[]),
        NotFoundException => (StatusCodes.Status404NotFound, "NOT_FOUND", []),
        ConflictException c => (StatusCodes.Status409Conflict, c.Code, []),
        Services.Updates.UpdateException u => (u.Code == "UPDATE_IN_PROGRESS" ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity, u.Code, []),
        ForbiddenOperationException f => (StatusCodes.Status403Forbidden, f.Code, []),
        OperationCanceledException or TimeoutException or SqlException { Number: -2 or 1205 } => (StatusCodes.Status503ServiceUnavailable, "TIMEOUT", []),
        ProviderUnavailableException => (StatusCodes.Status503ServiceUnavailable, "PROVIDER_UNAVAILABLE", []),
        GibPortalException g => (StatusCodes.Status502BadGateway, g.SessionExpired ? "GIB_PORTAL_SESSION_EXPIRED" : "GIB_PORTAL_ERROR", []),
        BadHttpRequestException b => (b.StatusCode, "INVALID_HTTP_REQUEST", []),
        SqlException { Number: >= 51000 and < 52000 } s => (StatusCodes.Status409Conflict, "DB_INTEGRITY_" + s.Number, []),
        _ => (StatusCodes.Status500InternalServerError, "INTERNAL_ERROR", []),
    };

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            await next(context);
        }
        catch (Exception ex) when (!context.Response.HasStarted
            && (ex is not OperationCanceledException || !context.RequestAborted.IsCancellationRequested))
        {
            var (status, code, details) = Map(ex);

            if (status == StatusCodes.Status500InternalServerError)
            {
                Log.Unhandled(logger, ex);
            }

            await ApiProblem.WriteAsync(context, status, code,
                status == StatusCodes.Status500InternalServerError ? "Beklenmeyen bir hata oluştu."
                    : code == "TIMEOUT" ? "İşlem zamanında tamamlanamadı. Yazma işleminde önce kaydın durumunu kontrol edin." : ex.Message, details);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "İşlenmeyen hata")]
        public static partial void Unhandled(ILogger logger, Exception exception);
    }
}
