using System.Diagnostics;
using Microsoft.Data.SqlClient;
using GIBFramework.Services.Auth;
using GIBFramework.Services.Compliance;
using GIBFramework.Services.Ubl;

namespace GIBFramework.DAL;

public sealed record ReadinessResult(bool Ready, string? Reason, long DurationMs, IReadOnlyList<string> Warnings);

public sealed class ReadinessCheck(
    DatabaseOptions database,
    DatabaseInitialization initialization,
    SchemaVerifier schema,
    IHostEnvironment environment,
    DemoOptions demo,
    SigningOptions signing,
    ProviderOptions providers,
    ComplianceEngine compliance,
    EFaturaDirectory directory,
    IClock clock,
    UblValidator ubl,
    DatabasePrivilegeCheck privileges,
    Middleware.UntrustedProxyMonitor proxies)
{
    private List<string> Warnings()
    {
        var warnings = new List<string>();
        if (proxies.Active)
        {
            warnings.Add("Tanımlı olmayan bir ters vekilden istek geliyor. IP kuralları ve hız sınırları için ReverseProxy:KnownProxies veya ReverseProxy:KnownNetworks ayarını yapın.");
        }

        if (privileges.Excessive)
        {
            warnings.Add("Uygulamanın SQL hesabı veritabanı sahibi (db_owner) yetkisiyle çalışıyor. Hesabı db_owner rolünden çıkarıp database/GIBFramework-AppRole.sql betiğindeki rolü verin.");
        }

        return warnings;
    }

    public async Task<ReadinessResult> CheckAsync(CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        ReadinessResult Result(string? reason = null) => new(reason is null, reason, timer.ElapsedMilliseconds, Warnings());

        if (string.IsNullOrWhiteSpace(database.ConnectionString))
        {
            return Result("Veritabanı bağlantısı yapılandırılmadı.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            await schema.VerifyAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Result("Veritabanı hazırlık denetimi zaman aşımına uğradı.");
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException)
        {
            return Result("Veritabanına bağlanılamadı veya uygulama şeması güncel değil.");
        }

        if (!initialization.Ready)
        {
            return Result("Veritabanı başlangıç işlemi tamamlanmadı.");
        }

        if (environment.IsDevelopment() || environment.IsEnvironment("Demo"))
        {
            return Result();
        }

        if (demo.Enabled || signing.Mode == SigningMode.DevSelfSigned)
        {
            return Result("Üretimde demo kapalı olmalı ve test imza sertifikası (DevSelfSigned) kullanılmamalıdır.");
        }

        if (providers.GibDirectEnabled && providers.GibDirectEnvironment != GibPortalEnvironment.Production)
        {
            return Result("GİB doğrudan entegrasyonu açık ancak test ortamına ayarlı (Providers:GibDirectEnvironment).");
        }

        if (signing.TrustedRootSha256.Any(hash => hash.Length != 64 || !hash.All(Uri.IsHexDigit)))
        {
            return Result("Signing:TrustedRootSha256 değerleri 64 haneli SHA-256 özeti olmalıdır.");
        }

        if (!directory.Ready)
        {
            return Result("Güncel e-Fatura PK listesi doğrulanamadı.");
        }

        var routing = compliance.RuleSet.EffectiveOn(clock.TurkeyToday).Where(compliance.Reviews.IsApproved)
            .Select(rule => rule.Kind).ToHashSet(StringComparer.Ordinal);
        if (!routing.Contains("EFaturaRouting") || !routing.Contains("EArchiveRouting"))
        {
            return Result("Bugün için onaylı e-Fatura ve e-Arşiv yönlendirme kuralları gereklidir.");
        }

        try
        {
            if (!ubl.ProductionValidationAvailable)
            {
                return Result("Üretim için sürüm ve SHA-256 özeti sabitlenmiş UBL doğrulama paketi gereklidir.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.Xml.XmlException or System.Xml.Schema.XmlSchemaException or System.Xml.Xsl.XsltException)
        {
            return Result("UBL doğrulama paketi yüklenemedi.");
        }

        return Result();
    }
}
