using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GIBFramework.Services.Signing;

public sealed class SigningCredential(X509Certificate2 certificate, AsymmetricAlgorithm key, bool ownsCertificate = false) : IDisposable
{
    public X509Certificate2 Certificate { get; } = certificate;

    public AsymmetricAlgorithm Key { get; } = key;

    public static SigningCredential FromCertificate(X509Certificate2 certificate, bool ownsCertificate = false)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        AsymmetricAlgorithm? key;
        try
        {
            key = (AsymmetricAlgorithm?)certificate.GetRSAPrivateKey() ?? certificate.GetECDsaPrivateKey();
        }
        catch (CryptographicException ex)
        {
            throw new DomainException("SIGN_NO_KEY", "İmza sertifikasının özel anahtarına erişilemiyor (kart takılı mı, sürücüsü kurulu mu?): " + ex.Message);
        }

        return new SigningCredential(certificate, key ?? throw new DomainException("SIGN_NO_KEY", "İmza sertifikasının özel anahtarına erişilemiyor."), ownsCertificate);
    }

    public void Dispose()
    {
        Key.Dispose();
        if (ownsCertificate) Certificate.Dispose();
    }
}
