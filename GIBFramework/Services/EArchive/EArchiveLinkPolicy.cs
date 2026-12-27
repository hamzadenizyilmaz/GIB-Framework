namespace GIBFramework.Services.EArchive;

/// <summary>e-Arşiv raporundaki faturaUrl alanı GİB'in erişebileceği bir adres olmalıdır.</summary>
public sealed class EArchiveLinkPolicy(AppOptions app, IHostEnvironment host)
{
    public void EnsurePublic()
    {
        var valid = Uri.TryCreate(app.PublicInvoiceBaseUrl, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps && !uri.IsLoopback || (host.IsDevelopment() && uri.Scheme is "http" or "https"));
        if (!valid)
        {
            throw new ValidationFailedException("EARSIV_PUBLIC_URL_REQUIRED",
                "e-Arşiv raporunda faturaların GİB'in erişebileceği HTTPS adresi zorunludur. Sistem ayarlarında dış erişim adresini tanımlayın.", []);
        }
    }
}
