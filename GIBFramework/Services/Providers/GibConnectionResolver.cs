using GIBFramework.Base.Extensions;
using GIBFramework.DAL;

namespace GIBFramework.Services.Providers;

/// <summary>Firmanın e-Fatura gönderiminde veya e-Arşiv raporunda kullanacağı ortak (kişisel olmayan) etkin GİB doğrudan bağlantısını seçer.</summary>
public sealed class GibConnectionResolver(SqlConnectionFactory connections, ProviderOptions options, IHostEnvironment host)
{
    public GibPortalEnvironment Environment => host.IsDevelopment() || host.IsEnvironment(ServiceCollectionExtensions.DemoEnvironment)
        ? GibPortalEnvironment.Test
        : options.GibDirectEnvironment;

    public async Task<GibConnection?> ResolveAsync(Guid tenantId, string supplierTaxId, EDocumentType documentType, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SELECT TOP (1) Id, EndpointBaseUrl, SenderAlias
              FROM dbo.ApiProviderProfiles
             WHERE TenantId = @t AND OwnerUserId IS NULL AND IsActive = 1 AND IsDefault = 1
               AND Provider = @provider AND Environment = @env
               AND TaxId = @tax AND (@provider = N'GibDirectEArsiv' OR NULLIF(LTRIM(RTRIM(SenderAlias)), N'') IS NOT NULL)
             ORDER BY UpdatedAt DESC;
            """).With("@t", tenantId).With("@env", Environment.ToString()).With("@tax", supplierTaxId)
            .With("@provider", documentType == EDocumentType.EArsiv ? "GibDirectEArsiv" : "GibDirectEFatura");
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new GibConnection(reader.GetGuid(0), Environment, reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? string.Empty : reader.GetString(2).Trim(), documentType)
            : null;
    }
}
