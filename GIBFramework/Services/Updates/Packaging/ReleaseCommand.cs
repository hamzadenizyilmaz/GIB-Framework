using System.Security.Cryptography;
using System.Text;

namespace GIBFramework.Services.Updates.Packaging;

public static class ReleaseCommand
{
    public const string Name = "release";

    public static async Task<int> RunAsync(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        string Option(string name) => Array.IndexOf(args, "--" + name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : throw new ArgumentException($"--{name} gerekli.");
        try
        {
            switch (args.FirstOrDefault())
            {
                case "keygen":
                    ReleaseKey.Create(Option("key-id"), Option("private-key"), Option("trusted-keys"));
                    Console.WriteLine($"Özel anahtar: {Path.GetFullPath(Option("private-key"))}");
                    return 0;
                case "pack":
                    Console.WriteLine(ReleasePackage.Pack(Option("publish"), Option("output"), Option("version")));
                    return 0;
                case "sign":
                {
                    using var key = RSA.Create();
                    key.ImportFromPem(Environment.GetEnvironmentVariable("GIB_UPDATE_SIGNING_KEY") is { Length: > 0 } pem ? pem : throw new ArgumentException("GIB_UPDATE_SIGNING_KEY tanımlı değil; imzasız paket yayımlanmaz."));
                    var version = Option("version");
                    var manifest = ReleasePackage.Sign(Path.Combine(Option("output"), UpdateManifest.AssetNameFor(version)), version, Option("commit"),
                        int.Parse(Option("min-schema")), int.Parse(Option("max-schema")), args.Contains("--requires-migration"), Option("key-id"), key);
                    Console.WriteLine($"{manifest.Asset} {manifest.Size} {manifest.Sha256}");
                    return 0;
                }
                case "verify":
                {
                    var manifest = await ReleasePackage.VerifyAsync(Option("output"), Option("version"), Option("commit"), int.Parse(Option("schema")), UpdateTrust.Load());
                    Console.WriteLine($"Doğrulandı: {manifest.Asset}, anahtar {manifest.KeyId}");
                    return 0;
                }
                default:
                    Console.WriteLine("""
                        GIB Framework yayın aracı: GIBFramework.exe release <komut>
                          keygen   --key-id <kimlik> --private-key <depo dışı dosya> --trusted-keys <trusted-keys.json>
                          pack     --publish <dizin> --output <dizin> --version <x.y.z>
                          sign     --output <dizin> --version <x.y.z> --commit <sha> --min-schema <n> --max-schema <n> --key-id <kimlik> [--requires-migration]
                          verify   --output <dizin> --version <x.y.z> --commit <sha> --schema <n>
                        """);
                    return args is [] or ["help"] ? 0 : 2;
            }
        }
        catch (Exception ex) when (ex is UpdateException or ArgumentException or FormatException or IOException or CryptographicException)
        {
            Console.Error.WriteLine(ex is UpdateException known ? $"{known.Code}: {known.Message}" : ex.Message);
            return 1;
        }
    }
}
