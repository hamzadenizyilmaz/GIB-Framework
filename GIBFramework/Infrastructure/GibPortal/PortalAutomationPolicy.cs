using Microsoft.AspNetCore.Mvc.Filters;

namespace GIBFramework.Infrastructure.GibPortal;

/// <summary>
/// GİB e-Arşiv ve e-Fatura portal bağlantısı erişim politikası.
/// <see cref="GibPortalOptions.Enabled"/> etkin olduğunda test ve (izin verildiyse) canlı GİB portallarına bağlantı açılır.
/// </summary>
public sealed class PortalAutomationPolicy(IHostEnvironment environment, GibPortalOptions options)
{
    public const string Code = "GIB_PORTAL_AUTOMATION_UNSUPPORTED";

    public const string Explanation =
        "GİB e-Arşiv / e-Fatura Portal bağlantısı sistem ayarlarından kapatılmış (GibPortal:Enabled=false). "
        + "Platform Sistem Ayarları üzerinden etkinleştirebilir veya resmî portaldan indirdiğiniz imzalı XML dosyasını içe aktarabilirsiniz.";

    public static IReadOnlyList<OfficialPortalLink> OfficialPortals { get; } =
    [
        new("e-Arşiv Portal", "https://earsivportal.efatura.gov.tr/intragiris.html", "e-Arşiv fatura düzenleme, imzalama ve iptal"),
        new("e-Fatura Portal", "https://portal.efatura.gov.tr/efatura/", "e-Fatura düzenleme ve gelen kutusu (mali mühür veya e-imza ile giriş)"),
        new("e-Fatura İptal/İtiraz", "https://portal.efatura.gov.tr/FaturaIptal/", "e-Fatura iptal ve itiraz bildirimleri"),
    ];

    public bool Allowed => options.Enabled && environment is not null;

    public void EnsureAllowed()
    {
        if (!Allowed)
        {
            throw new ForbiddenOperationException(Code, Explanation);
        }
    }
}

public sealed record OfficialPortalLink(string Name, string Url, string Purpose);

/// <summary>Portal istemcilerinin yalnızca resmî GİB portal alan adlarına istek göndermesini garanti eder.</summary>
internal sealed class PortalAutomationHandler(PortalAutomationPolicy policy, GibPortalOptions options, Services.Compliance.EFaturaOptions efatura) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        policy.EnsureAllowed();
        var host = request.RequestUri?.IdnHost;
        var testArchiveHost = new Uri(options.TestBaseUrl).IdnHost;
        var prodArchiveHost = new Uri(options.ProductionBaseUrl).IdnHost;
        var testEFaturaHost = new Uri(efatura.TestLoginUrl).IdnHost;
        var prodEFaturaHost = new Uri(efatura.ProductionLoginUrl).IdnHost;

        var isAllowedHost = string.Equals(host, testArchiveHost, StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, prodArchiveHost, StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, testEFaturaHost, StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, prodEFaturaHost, StringComparison.OrdinalIgnoreCase);

        if (!isAllowedHost)
        {
            throw new ForbiddenOperationException(PortalAutomationPolicy.Code, "Portal istemcisi yalnızca resmî GİB portal alan adlarına bağlanabilir.");
        }

        if (string.Equals(host, prodArchiveHost, StringComparison.OrdinalIgnoreCase) && !options.AllowProduction)
        {
            throw new ForbiddenOperationException("GIB_PORTAL_PRODUCTION_DISABLED", "Canlı GİB e-Arşiv Portal bağlantısı kapalı (GibPortal:AllowProduction=false).");
        }

        return base.SendAsync(request, cancellationToken);
    }
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class PortalAutomationOnlyAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.ActionDescriptor.EndpointMetadata.OfType<WithoutPortalAutomationAttribute>().Any())
        {
            context.HttpContext.RequestServices.GetRequiredService<PortalAutomationPolicy>().EnsureAllowed();
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class WithoutPortalAutomationAttribute : Attribute;
