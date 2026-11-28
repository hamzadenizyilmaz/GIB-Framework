using System.Diagnostics;
using GIBFramework.DAL.Audit;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Auth;
using Microsoft.AspNetCore.Routing;

namespace GIBFramework.Middleware;

public sealed class OperationAuditMiddleware(RequestDelegate next, AuditBackgroundQueue queue, IClock clock, ILogger<OperationAuditMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext http, ITenantContext tenant)
    {
        if (!http.Request.Path.StartsWithSegments("/v3/api") || http.GetEndpoint() is not RouteEndpoint route
            || http.User.Identity?.IsAuthenticated != true)
        {
            await next(http);
            return;
        }

        var scope = tenant.TenantId ?? Guid.Empty;
        var outcome = 500;
        try
        {
            await next(http);
            outcome = http.Response.StatusCode;
        }
        catch (Exception ex)
        {
            outcome = ex switch
            {
                OperationCanceledException => 499,
                ForbiddenOperationException => 403,
                NotFoundException => 404,
                ConflictException => 409,
                DomainException or ValidationFailedException => 422,
                ProviderUnavailableException => 503,
                _ => 500,
            };
            throw;
        }
        finally
        {
            try
            {
                var id = http.Request.RouteValues.Values.Select(v => v?.ToString()).FirstOrDefault(v => Guid.TryParse(v, out _));
                var endpoint = route.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>();
                var rawRoute = route.RoutePattern.RawText ?? http.Request.Path.Value ?? string.Empty;
                var method = http.Request.Method;
                var action = ResolveAuditAction(method, rawRoute);
                var label = DescribeOperation(method, rawRoute, endpoint?.ActionName);
                var actorType = tenant.IsSystem ? ActorType.System
                    : http.User.Identity?.AuthenticationType == ApiKeyAuthenticationHandler.SchemeName
                        || tenant.UserId?.StartsWith("entegrasyon:", StringComparison.Ordinal) == true ? ActorType.ApiClient : ActorType.User;
                queue.TryEnqueue(new QueuedAuditItem(
                    scope,
                    tenant.UserId,
                    actorType,
                    tenant.Ip ?? http.Connection.RemoteIpAddress?.ToString(),
                    tenant.UserAgent ?? http.Request.Headers.UserAgent.ToString(),
                    tenant.CorrelationId ?? http.Items[CorrelationIdMiddleware.ItemKey] as string,
                    Activity.Current?.TraceId.ToString(),
                    [.. tenant.Roles],
                    new AuditEntry(action, endpoint?.ControllerName ?? "Endpoint", id,
                        outcome < 400 ? "Success" : "Failure",
                        new
                        {
                            method,
                            route = rawRoute,
                            operation = endpoint?.ActionName,
                            label,
                            query = SanitizeQueryString(http.Request.QueryString.HasValue ? http.Request.QueryString.Value : null),
                            status = outcome,
                        }),
                    clock.UtcNow));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Denetim kaydı kuyruğa eklenemedi. İz kimliği {TraceId}", http.TraceIdentifier);
            }
        }
    }

    private static string? SanitizeQueryString(string? queryString)
    {
        if (string.IsNullOrWhiteSpace(queryString)) return null;
        var parsed = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(queryString);
        if (parsed.Count == 0) return null;
        var masked = parsed.Select(kvp =>
        {
            var k = kvp.Key;
            var sensitive = k.Contains("token", StringComparison.OrdinalIgnoreCase)
                || k.Contains("pass", StringComparison.OrdinalIgnoreCase)
                || k.Contains("secret", StringComparison.OrdinalIgnoreCase)
                || k.Contains("key", StringComparison.OrdinalIgnoreCase)
                || k.Contains("totp", StringComparison.OrdinalIgnoreCase);
            return $"{Uri.EscapeDataString(k)}={(sensitive ? "***" : Uri.EscapeDataString(kvp.Value.ToString()))}";
        });
        return "?" + string.Join("&", masked);
    }

    private static string ResolveAuditAction(string method, string route)
    {
        if (route.StartsWith("v3/api/audit", StringComparison.OrdinalIgnoreCase)) return "AUDIT_ACCESSED";
        if (route.Contains("/export", StringComparison.OrdinalIgnoreCase)) return "USER_EXPORTED";
        if (route.Contains("/pdf", StringComparison.OrdinalIgnoreCase)
            || route.Contains("/ubl", StringComparison.OrdinalIgnoreCase)
            || route.Contains("/html", StringComparison.OrdinalIgnoreCase)
            || route.Contains("/download", StringComparison.OrdinalIgnoreCase)
            || route.Contains("/label", StringComparison.OrdinalIgnoreCase))
            return "USER_DOWNLOADED";
        if (HttpMethods.IsPost(method) && route.Contains("/delete", StringComparison.OrdinalIgnoreCase)) return "USER_DELETED";
        if (HttpMethods.IsDelete(method)) return "USER_DELETED";
        if (HttpMethods.IsPost(method) && route.Contains("/update", StringComparison.OrdinalIgnoreCase)) return "USER_UPDATED";
        if (HttpMethods.IsPut(method) || HttpMethods.IsPatch(method)) return "USER_UPDATED";
        if (HttpMethods.IsPost(method)) return "USER_CREATED_OR_EXECUTED";
        if (HttpMethods.IsGet(method)) return "USER_VIEWED";
        return "API_REQUEST";
    }

    private static string DescribeOperation(string method, string route, string? actionName)
    {
        var r = route.ToLowerInvariant();
        if (r.Contains("/export")) return "Dışa aktarma (Excel / PDF)";
        if (r.Contains("/pdf") || r.Contains("/ubl") || r.Contains("/html") || r.Contains("/download")) return "Belge / dosya indirme";
        if (r.Contains("/send")) return "Doğrudan fatura gönderimi (E-posta / SMS)";
        if (r.Contains("cargo")) return $"Kargo işlemi ({actionName ?? method})";
        if (r.Contains("orders")) return $"Sipariş işlemi ({actionName ?? method})";
        if (r.Contains("reports")) return $"Rapor sorgulama ({actionName ?? method})";
        if (r.Contains("backup")) return $"Yedekleme işlemi ({actionName ?? method})";
        if (r.Contains("security")) return $"Güvenlik ayarı / IP kuralı ({actionName ?? method})";
        return HttpMethods.IsGet(method) ? $"Görüntüleme ({actionName ?? r})" : $"İşlem ({actionName ?? method})";
    }
}
