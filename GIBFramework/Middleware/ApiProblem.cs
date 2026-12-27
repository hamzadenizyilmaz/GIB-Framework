using System.Diagnostics;
using System.Text.RegularExpressions;
using GIBFramework.Models.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GIBFramework.Middleware;

/// <summary>Bütün API hata yanıtlarının ortak gövdesi: code, catalogCode, correlationId, operationId, retryable ve ayrıntılar.</summary>
public static partial class ApiProblem
{
    public static ProblemDetails Create(HttpContext context, int status, string code, string title, IReadOnlyList<string>? details = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Type = $"https://gibframework.local/errors/{code}",
            Instance = context.Request.Path,
        };
        problem.Extensions["code"] = code;
        problem.Extensions["catalogCode"] = ErrorCatalog.CanonicalCode(code, status);
        problem.Extensions["correlationId"] = context.Items[CorrelationIdMiddleware.ItemKey];
        problem.Extensions["operationId"] = Activity.Current?.Id ?? context.TraceIdentifier;
        problem.Extensions["retryable"] = HttpMethods.IsGet(context.Request.Method) && ErrorCatalog.IsSafeReadRetryable(code, status);
        if (details is { Count: > 0 })
        {
            problem.Extensions["details"] = details;
        }

        return problem;
    }

    public static Task WriteAsync(HttpContext context, int status, string code, string title, IReadOnlyList<string>? details = null) =>
        WriteAsync(context, Create(context, status, code, title, details));

    public static Task WriteAsync(HttpContext context, ProblemDetails problem)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(problem);
        context.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        context.Response.Headers.CacheControl = "no-store";
        return context.Response.WriteAsJsonAsync(problem, JsonDefaults.Options, contentType: "application/problem+json");
    }

    public static ObjectResult Result(HttpContext context, int status, string code, string title) =>
        new(Create(context, status, code, title)) { StatusCode = status, ContentTypes = { "application/problem+json" } };

    /// <summary>Çatının gövdesiz ürettiği durumlar (yetkilendirme, yönlendirme, hız sınırı) için kod ve Türkçe açıklama.</summary>
    public static Task WriteForStatusAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var status = context.Response.StatusCode;
        var (code, title) = status switch
        {
            400 => ("INVALID_HTTP_REQUEST", "İstek işlenemedi."),
            401 => ("UNAUTHORIZED", "Oturum açmanız gerekiyor veya oturumunuz sona erdi."),
            403 => ("FORBIDDEN", "Bu işlem için yetkiniz bulunmuyor."),
            404 => ("NOT_FOUND", "İstenen kayıt veya adres bulunamadı."),
            405 => ("METHOD_NOT_ALLOWED", "Bu adres istenen işlemi desteklemiyor."),
            413 => ("INVALID_HTTP_REQUEST", "Gönderilen veri izin verilen boyutu aşıyor."),
            415 => ("UNSUPPORTED_MEDIA_TYPE", "Gönderilen içerik türü desteklenmiyor."),
            429 => ("RATE_LIMITED", "Kısa sürede çok fazla istek gönderildi. Biraz bekleyip yeniden deneyin."),
            502 or 503 or 504 => ("SERVICE_UNAVAILABLE", "Hizmet şu anda kullanılamıyor."),
            >= 500 => ("INTERNAL_ERROR", "Beklenmeyen bir hata oluştu."),
            _ => ("INVALID_HTTP_REQUEST", "İstek işlenemedi."),
        };
        return WriteAsync(context, status, code, title);
    }

    public static IActionResult InvalidModel(ActionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var errors = context.ModelState
            .Where(e => e.Value is { Errors.Count: > 0 })
            .ToDictionary(e => FieldName(e.Key), e => e.Value!.Errors.Select(Message).Distinct().ToArray());
        var details = errors.SelectMany(e => e.Value.Select(m => e.Key.Length == 0 ? m : $"{e.Key}: {m}")).ToArray();
        var problem = Create(context.HttpContext, StatusCodes.Status400BadRequest, "REQUEST_INVALID", "Gönderilen bilgilerde eksik veya hatalı alan var.", details);
        problem.Extensions["errors"] = errors;
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
    }

    private static string FieldName(string key) => key.StartsWith("$.", StringComparison.Ordinal) ? key[2..] : key == "$" ? string.Empty : key;

    /// <summary>Çatının İngilizce iletileri tür adı içerebilir; kullanıcıya yalnız sade karşılığı gösterilir.</summary>
    private static string Message(ModelError error)
    {
        var text = error.ErrorMessage;
        if (text.Length == 0 || text.StartsWith("The JSON value", StringComparison.Ordinal) || text.Contains("Path: $", StringComparison.Ordinal))
        {
            return "Geçersiz değer.";
        }

        if (!text.StartsWith("The ", StringComparison.Ordinal) && !text.StartsWith("A ", StringComparison.Ordinal) && !text.StartsWith("JSON ", StringComparison.Ordinal))
        {
            return text;
        }

        if (text.Contains("required", StringComparison.Ordinal))
        {
            return "Zorunlu alan.";
        }

        var limits = Limits().Matches(text).Select(m => m.Value).ToArray();
        return (text.Contains("maximum length", StringComparison.Ordinal), text.Contains("minimum length", StringComparison.Ordinal), text.Contains("between", StringComparison.Ordinal), limits) switch
        {
            (true, true, _, [var first, var second, ..]) => $"Uzunluk {Math.Min(long.Parse(first, System.Globalization.CultureInfo.InvariantCulture), long.Parse(second, System.Globalization.CultureInfo.InvariantCulture))} ile {Math.Max(long.Parse(first, System.Globalization.CultureInfo.InvariantCulture), long.Parse(second, System.Globalization.CultureInfo.InvariantCulture))} karakter arasında olmalıdır.",
            (true, _, _, [var max, ..]) => $"En fazla {max} karakter olabilir.",
            (_, true, _, [var min, ..]) => $"En az {min} karakter olmalıdır.",
            (_, _, true, [var low, var high, ..]) => $"Değer {low} ile {high} arasında olmalıdır.",
            _ => "Geçersiz değer.",
        };
    }

    [GeneratedRegex(@"(?<![\w.])\d+(?![\w.]*[A-Za-z])")]
    private static partial Regex Limits();
}
