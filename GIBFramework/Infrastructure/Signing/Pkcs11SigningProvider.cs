using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using GIBFramework.Services.Signing;

namespace GIBFramework.Infrastructure.Signing;

public sealed class Pkcs11SigningProvider(SigningOptions options, Func<SigningModuleOptions, Pkcs11Module>? load = null) : ISigningProvider, IDisposable
{
    private static readonly uint[] PinProblems = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4];
    private static readonly uint[] SessionProblems = [0x30, 0x31, 0x32, 0xB0, 0xB3, 0xE0, 0xE1, 0x101];
    private readonly ConcurrentDictionary<string, Connection> _connections = new(StringComparer.OrdinalIgnoreCase);

    public SigningMode Mode => SigningMode.Pkcs11;

    public SigningCredential Open(SigningKeyReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return Connect(reference.Module).Open(Normalize(reference.Thumbprint));
    }

    public IReadOnlyList<X509Certificate2> List(SigningKeyReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return Connect(reference.Module).List();
    }

    private Connection Connect(string? name)
    {
        var module = options.Modules.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new DomainException("SIGN_PKCS11_MODULE", "Seçilen HSM / PKCS#11 modülü sunucuda tanımlı değil. Sunucu yöneticisi Signing:Modules ayarına eklemelidir.");
        return _connections.GetOrAdd(module.Name, _ => new Connection(module, load ?? (m => new Pkcs11Module(m.LibraryPath))));
    }

    private static string Normalize(string? value) => (value ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    public void Dispose()
    {
        foreach (var connection in _connections.Values) connection.Dispose();
        _connections.Clear();
    }

    private sealed class Connection(SigningModuleOptions settings, Func<SigningModuleOptions, Pkcs11Module> load) : IDisposable
    {
        private readonly Lock _gate = new();
        private Pkcs11Module? _module;
        private uint? _session;
        private string? _rejectedPin;

        public SigningCredential Open(string thumbprint)
        {
            var match = Run((module, session) => module.Certificates(session).FirstOrDefault(c => c.Certificate.Thumbprint == thumbprint));
            if (match.Certificate is null)
                throw new DomainException("SIGN_CERT_NOT_FOUND", "Seçilen sertifika HSM / kart üzerinde bulunamadı.");
            using var publicKey = SigningAlgorithms.PublicKey(match.Certificate);
            _ = SigningAlgorithms.SignatureMethod(publicKey);
            AsymmetricAlgorithm key = publicKey is RSA rsa
                ? new TokenRsa(rsa.ExportParameters(false), input => Sign(match.Id, input, ecdsa: false))
                : new TokenEcdsa(((ECDsa)publicKey).ExportParameters(false), hash => Sign(match.Id, hash, ecdsa: true));
            return new SigningCredential(match.Certificate, key, ownsCertificate: true);
        }

        public IReadOnlyList<X509Certificate2> List() => Run((module, session) => module.Certificates(session).Where(c => module.PrivateKey(session, c.Id) is not null).Select(c => c.Certificate).ToList());

        private byte[] Sign(byte[] id, byte[] input, bool ecdsa) => Run((module, session) =>
            module.SignHash(session, module.PrivateKey(session, id) ?? throw new DomainException("SIGN_NO_PRIVATE_KEY", "Sertifikanın özel anahtarı HSM / kart üzerinde bulunamadı."), input, ecdsa, Pin()));

        private string? Pin()
        {
            var pin = string.IsNullOrWhiteSpace(settings.PinVariable) ? null : Environment.GetEnvironmentVariable(settings.PinVariable);
            if (string.IsNullOrEmpty(pin) && !string.IsNullOrWhiteSpace(settings.PinVariable))
                throw new DomainException("SIGN_PKCS11_PIN", $"HSM / kart PIN değeri {settings.PinVariable} ortam değişkeninde tanımlı değil.");
            return pin;
        }

        private T Run<T>(Func<Pkcs11Module, uint, T> work)
        {
            lock (_gate)
            {
                var reopened = false;
                while (true)
                {
                    try
                    {
                        var module = _module ??= load(settings);
                        _session ??= Login(module);
                        return work(module, _session.Value);
                    }
                    catch (Pkcs11Exception ex) when (PinProblems.Contains(ex.Code))
                    {
                        _rejectedPin = Pin();
                        Reset();
                        throw new DomainException("SIGN_PKCS11_PIN", "HSM / kart PIN değerini kabul etmedi. Kartın kilitlenmemesi için PIN değişene kadar yeniden denenmeyecek.");
                    }
                    catch (Pkcs11Exception ex) when (SessionProblems.Contains(ex.Code) && !reopened)
                    {
                        reopened = true;
                        Reset();
                    }
                    catch (Pkcs11Exception ex)
                    {
                        Reset();
                        throw new ProviderUnavailableException($"HSM / kart kullanılamıyor (0x{ex.Code:X8}). Cihazın takılı ve hazır olduğunu denetleyin.");
                    }
                }
            }
        }

        private uint Login(Pkcs11Module module)
        {
            var pin = Pin();
            if (pin is not null && pin == _rejectedPin)
                throw new DomainException("SIGN_PKCS11_PIN", "HSM / kart PIN değeri daha önce reddedildi. Doğru PIN tanımlanıp uygulama yeniden başlatılana kadar denenmeyecek.");
            var tokens = module.Tokens().Where(t => (string.IsNullOrWhiteSpace(settings.TokenSerial) || t.Serial == settings.TokenSerial)
                && (string.IsNullOrWhiteSpace(settings.TokenLabel) || t.Label == settings.TokenLabel)).ToList();
            return tokens.Count switch
            {
                0 => throw new ProviderUnavailableException("HSM / kart bulunamadı. Cihazın takılı olduğunu ve modül ayarındaki seri numarasını denetleyin."),
                1 => module.OpenSession(tokens[0].Slot, pin),
                _ => throw new DomainException("SIGN_PKCS11_MODULE", "Birden fazla kart takılı. Signing:Modules altında TokenSerial tanımlayın."),
            };
        }

        private void Reset()
        {
            if (_session is { } session) _module?.CloseSession(session);
            _session = null;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                Reset();
                _module?.Dispose();
                _module = null;
            }
        }
    }

    private sealed class TokenRsa(RSAParameters parameters, Func<byte[], byte[]> sign) : RSA
    {
        private static readonly byte[] Sha256Prefix = [0x30, 0x31, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x01, 0x05, 0x00, 0x04, 0x20];

        public override int KeySize { get => parameters.Modulus!.Length * 8; set => throw new NotSupportedException(); }

        public override RSAParameters ExportParameters(bool includePrivateParameters) =>
            includePrivateParameters ? throw new CryptographicException("Özel anahtar cihazın dışına çıkarılamaz.") : parameters;

        public override void ImportParameters(RSAParameters parameters) => throw new NotSupportedException();

        public override byte[] SignHash(byte[] hash, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) =>
            hashAlgorithm == HashAlgorithmName.SHA256 && padding == RSASignaturePadding.Pkcs1 ? sign([.. Sha256Prefix, .. hash]) : throw new NotSupportedException();
    }

    private sealed class TokenEcdsa(ECParameters parameters, Func<byte[], byte[]> sign) : ECDsa
    {
        public override int KeySize { get => parameters.Curve.Oid.FriendlyName switch { "nistP384" or "ECDSA_P384" => 384, "nistP521" or "ECDSA_P521" => 521, _ => 256 }; set => throw new NotSupportedException(); }

        public override ECParameters ExportParameters(bool includePrivateParameters) =>
            includePrivateParameters ? throw new CryptographicException("Özel anahtar cihazın dışına çıkarılamaz.") : parameters;

        public override byte[] SignHash(byte[] hash) => sign(hash);

        public override bool VerifyHash(byte[] hash, byte[] signature)
        {
            using var key = Create(parameters);
            return key.VerifyHash(hash, signature);
        }
    }
}
