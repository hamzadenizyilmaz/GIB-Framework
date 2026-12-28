using System.Security.Cryptography.X509Certificates;
using System.Xml;
using GIBFramework.Services.Signing;

namespace GIBFramework.Contracts;

public interface ISigningCertificateProvider
{
    SigningMode Mode { get; }

    X509Certificate2 GetSigningCertificate();

    SigningCredential GetSigningCredential() => SigningCredential.FromCertificate(GetSigningCertificate());
}

public sealed record SigningKeyReference(SigningMode Mode, string Thumbprint, string? StoreLocation = null, string? Module = null);

public interface ISigningProvider
{
    SigningMode Mode { get; }

    SigningCredential Open(SigningKeyReference reference);

    IReadOnlyList<X509Certificate2> List(SigningKeyReference reference);
}

public sealed record SignatureVerification(bool IsPresent, bool IsValid, string? SignerSubject, string? Problem,
    bool IntegrityValid = false, bool? CertificateTrusted = null);

public interface IXmlSigner
{
    void EnsureCertificateBelongsTo(string supplierTaxId);

    XmlDocument Sign(XmlDocument document, string signatureId);

    Task<SignatureVerification> VerifyAsync(XmlDocument document, CancellationToken ct, bool requireTrustedCertificate = false);
}
