using System.Text.Json;
using System.Text.Json.Serialization;

namespace GIBFramework.Services.Updates;

public sealed record UpdateManifest
{
    public const int CurrentFormat = 1;
    public const string ProductName = "GIBFramework";
    public const string ServerComponent = "server";
    public const string RuntimeId = "win-x64";
    public const string FileName = "update-manifest.json";
    public const string SignatureFileName = "update-manifest.json.sig";
    public const int MaxBytes = 64 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        NumberHandling = JsonNumberHandling.Strict,
        WriteIndented = true,
    };

    public required int Format { get; init; }
    public required string Product { get; init; }
    public required string Component { get; init; }
    public required string Version { get; init; }
    public required string Tag { get; init; }
    public required string Commit { get; init; }
    public required string Rid { get; init; }
    public required string Asset { get; init; }
    public required long Size { get; init; }
    public required string Sha256 { get; init; }
    public required int MinSchema { get; init; }
    public required int MaxSchema { get; init; }
    public required bool RequiresMigration { get; init; }
    public required string KeyId { get; init; }

    public static string AssetNameFor(string version) => $"GIBFramework-v{version}-win-x64.zip";

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    public static UpdateManifest Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > MaxBytes) throw new UpdateException("UPDATE_MANIFEST_INVALID", "Paket tanımı boş veya çok büyük.");
        try
        {
            return JsonSerializer.Deserialize<UpdateManifest>(bytes, Json) ?? throw new JsonException();
        }
        catch (JsonException ex)
        {
            throw new UpdateException("UPDATE_MANIFEST_INVALID", "Paket tanımı okunamadı veya beklenen alanları taşımıyor.", ex);
        }
    }
}
