using System.Globalization;
using GIBFramework.Base.Extensions;
using GIBFramework.DAL;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Services.Cargo;

public sealed record CargoCarrierDefinition(
    string Code,
    string BrandName,
    string LegalTitle,
    string? TaxOffice,
    string? TaxId,
    string? Website,
    string? ApiBaseUrl,
    string? TrackingUrlTemplate,
    string[] SlugTokens,
    int? KargonomiProviderId,
    bool IsAggregator,
    bool IsDefault,
    bool IsActive,
    ShippingProviderCapability Capability);

public static class CargoCatalog
{
    public static string NormalizeToken(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var lower = input.Trim().ToLower(CultureInfo.GetCultureInfo("tr-TR"));
        Span<char> buf = stackalloc char[lower.Length];
        var len = 0;
        foreach (var ch in lower)
        {
            var mapped = ch switch
            {
                'ı' or 'i' => 'i',
                'ğ' => 'g',
                'ü' => 'u',
                'ş' => 's',
                'ö' => 'o',
                'ç' => 'c',
                _ when char.IsLetterOrDigit(ch) => ch,
                _ => '\0',
            };
            if (mapped != '\0') buf[len++] = mapped;
        }
        return new string(buf[..len]);
    }
}

/// <summary>Bütün firmalara ortak kargo kataloğunun önbelleği. Tekildir; istek kapsamındaki bağlantı fabrikasını tutmaz.</summary>
public sealed class CargoCatalogStore(IServiceScopeFactory scopes, IClock clock)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private volatile Snapshot? cache;

    private sealed record Snapshot(IReadOnlyList<CargoCarrierDefinition> All, DateTimeOffset ExpiresAt);

    public void Invalidate() => cache = null;

    public async Task<IReadOnlyList<CargoCarrierDefinition>> GetAllAsync(CancellationToken ct)
    {
        var snap = cache;
        if (snap is not null && snap.ExpiresAt > clock.UtcNow) return snap.All;

        await gate.WaitAsync(ct);
        try
        {
            snap = cache;
            if (snap is not null && snap.ExpiresAt > clock.UtcNow) return snap.All;

            var rows = await LoadFromDbAsync(ct);
            cache = new Snapshot(rows, clock.UtcNow.AddMinutes(5));
            return rows;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<IReadOnlyList<CargoCarrierDefinition>> GetActiveAsync(CancellationToken ct) =>
        [.. (await GetAllAsync(ct)).Where(d => d.IsActive)];

    public async Task<IReadOnlyList<ShippingProviderCapability>> GetCapabilitiesAsync(CancellationToken ct) =>
        [.. (await GetAllAsync(ct)).Where(d => d.IsActive).Select(d => d.Capability)];

    public async Task<CargoCarrierDefinition?> FindAsync(string? code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var trimmed = code.Trim();
        return (await GetAllAsync(ct)).FirstOrDefault(d => string.Equals(d.Code, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<bool> IsExcludedCarrierAsync(string? codeOrName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(codeOrName)) return false;
        var norm = CargoCatalog.NormalizeToken(codeOrName);
        if (norm.Length == 0) return false;

        foreach (var def in (await GetAllAsync(ct)).Where(d => !d.IsActive))
        {
            if (string.Equals(def.Code, codeOrName.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
            foreach (var token in def.SlugTokens)
            {
                if (token.Length > 0 && (norm == token || norm.Contains(token, StringComparison.Ordinal)))
                    return true;
            }
        }
        return false;
    }

    public async Task<string> MapSlugToCarrierCodeAsync(string? slugOrName, string? fallbackId, CancellationToken ct)
    {
        var norm = CargoCatalog.NormalizeToken(slugOrName ?? string.Empty);
        var active = await GetActiveAsync(ct);
        if (norm.Length > 0)
        {
            foreach (var def in active)
            {
                if (string.Equals(def.Code, slugOrName?.Trim(), StringComparison.OrdinalIgnoreCase))
                    return def.Code;
                if (def.SlugTokens.Any(t => t.Length > 0 && (norm == t || norm.Contains(t, StringComparison.Ordinal))))
                    return def.Code;
            }
        }

        if (!string.IsNullOrWhiteSpace(slugOrName)) return slugOrName.Trim();
        if (!string.IsNullOrWhiteSpace(fallbackId)) return fallbackId.Trim();
        return active.FirstOrDefault(d => d.IsDefault)?.Code ?? active.FirstOrDefault()?.Code ?? string.Empty;
    }

    public async Task<int?> ResolveKargonomiProviderIdAsync(string? codeOrName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(codeOrName)) return null;
        var norm = CargoCatalog.NormalizeToken(codeOrName);
        foreach (var def in (await GetActiveAsync(ct)).Where(d => d.KargonomiProviderId is > 0))
        {
            if (string.Equals(def.Code, codeOrName.Trim(), StringComparison.OrdinalIgnoreCase)
                || def.SlugTokens.Any(t => t.Length > 0 && (norm == t || norm.Contains(t, StringComparison.Ordinal))))
            {
                return def.KargonomiProviderId;
            }
        }
        return null;
    }

    public string? BuildTrackingUrlCached(string? carrierCode, string? trackingNumber)
    {
        if (string.IsNullOrWhiteSpace(trackingNumber)) return null;
        var defs = cache?.All;
        if (defs is null || defs.Count == 0) return null;
        return FormatTrackingUrl(defs, carrierCode, trackingNumber);
    }

    public async Task<string?> BuildTrackingUrlAsync(string? carrierCode, string? trackingNumber, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(trackingNumber)) return null;
        var defs = await GetAllAsync(ct);
        return FormatTrackingUrl(defs, carrierCode, trackingNumber);
    }

    private static string? FormatTrackingUrl(IReadOnlyList<CargoCarrierDefinition> defs, string? carrierCode, string trackingNumber)
    {
        var trk = Uri.EscapeDataString(trackingNumber.Trim());
        var norm = CargoCatalog.NormalizeToken(carrierCode ?? string.Empty);
        var matched = defs.FirstOrDefault(d => d.IsActive && string.Equals(d.Code, carrierCode?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? defs.FirstOrDefault(d => d.IsActive && norm.Length > 0 && d.SlugTokens.Any(t => t.Length > 0 && (norm == t || norm.Contains(t, StringComparison.Ordinal))))
            ?? defs.FirstOrDefault(d => d.IsActive && d.IsDefault && !string.IsNullOrWhiteSpace(d.TrackingUrlTemplate));
        if (matched is null || string.IsNullOrWhiteSpace(matched.TrackingUrlTemplate)) return null;
        return matched.TrackingUrlTemplate.Replace("{code}", trk, StringComparison.Ordinal);
    }

    private async Task<IReadOnlyList<CargoCarrierDefinition>> LoadFromDbAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await using var conn = await scope.ServiceProvider.GetRequiredService<SqlConnectionFactory>().OpenSystemAsync(ct);
        await using var cmd = conn.Command("SELECT * FROM dbo.CargoCarrierDefinitions ORDER BY SortOrder, Code");
        var list = new List<CargoCarrierDefinition>();
        try
        {
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var code = r.Get<string>("Code");
                var brand = r.Get<string>("BrandName");
                var isAgg = r.Get<bool>("IsAggregator");
                var rawTokens = r.GetNullableString("SlugTokens") ?? string.Empty;
                var tokens = rawTokens.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(CargoCatalog.NormalizeToken)
                    .Where(t => t.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                var reqJson = r.GetNullableString("RequiredFieldsJson");
                IReadOnlyList<string> reqFields = string.IsNullOrWhiteSpace(reqJson)
                    ? []
                    : JsonDefaults.Deserialize<List<string>>(reqJson);
                var ordProv = r.GetOrdinal("KargonomiProviderId");
                int? kargonomiId = r.IsDBNull(ordProv) ? null : r.GetInt32(ordProv);

                var cap = new ShippingProviderCapability(
                    code,
                    brand,
                    isAgg,
                    r.Get<string>("AuthType"),
                    reqFields,
                    r.Get<bool>("SupportsLiveRates"),
                    r.Get<bool>("SupportsDrafts"),
                    r.Get<bool>("SupportsShipmentCreation"),
                    r.Get<bool>("SupportsOfficialPdfLabel"),
                    r.Get<bool>("SupportsTracking"),
                    r.Get<bool>("SupportsCancellation"),
                    r.Get<bool>("SupportsWebhooks"),
                    r.GetNullableString("OfficialDocsUrl") ?? string.Empty,
                    r.Get<string>("IntegrationStatus"));

                list.Add(new CargoCarrierDefinition(
                    code,
                    brand,
                    r.Get<string>("LegalTitle"),
                    r.GetNullableString("TaxOffice"),
                    r.GetNullableString("TaxId"),
                    r.GetNullableString("Website"),
                    r.GetNullableString("ApiBaseUrl"),
                    r.GetNullableString("TrackingUrlTemplate"),
                    tokens,
                    kargonomiId,
                    isAgg,
                    r.Get<bool>("IsDefault"),
                    r.Get<bool>("IsActive"),
                    cap));
            }
        }
        catch (SqlException)
        {
            // Table may not exist yet during early bootstrap.
        }
        return list;
    }
}
