using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace GIBFramework.Services.Compliance;

public sealed class EFaturaOptions
{
    public const string Section = "EFatura";
    public bool Enabled { get; set; } = true;
    public bool AllowProductionLogin { get; set; }
    public string ProductionLoginUrl { get; set; } = "https://portal.efatura.gov.tr/efatura/";
    public string TestLoginUrl { get; set; } = "https://test.efatura.gov.tr/efatura/";
    public string DirectoryPath { get; set; } = "";

    internal static void ValidateEndpoints(EFaturaOptions options)
    {
        ValidateLoginUrl(options.ProductionLoginUrl, "portal.efatura.gov.tr");
        ValidateLoginUrl(options.TestLoginUrl, "test.efatura.gov.tr");
    }

    internal static Uri ValidateLoginUrl(string url, string expectedHost)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IdnHost.Equals(expectedHost, StringComparison.OrdinalIgnoreCase) || !uri.IsDefaultPort
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw new InvalidOperationException($"GİB e-Fatura giriş adresi HTTPS üzerinden {expectedHost} olmalıdır.");
        }

        return uri;
    }
}

public sealed record Registration(bool Registered, string[] Aliases, string Source, DateTimeOffset? AsOf, string? Title = null)
{
    public string? Choose(string? requested)
    {
        if (!Registered) return null;
        if (Source == "Sandbox") return requested;
        if (Aliases.Length == 1) return Aliases[0];
        if (requested != null && Aliases.Contains(requested, StringComparer.Ordinal)) return requested;
        throw new ValidationFailedException("EFATURA_ALIAS", "Alıcının birden fazla posta kutusu var. Etkin bir etiket seçin.", []);
    }
}

public sealed record LivePkEntry(string Identifier, string Alias, string? Title, DateTimeOffset CreatedAt);

// A trusted operator publishes the complete PK snapshot and then its manifest atomically,
// OR an authenticated GİB e-Fatura Portal session syncs the live INVOICE PK list (Test/Portal).
// The registered population is common to all tenants. Customer data is never cached here.
public sealed class EFaturaDirectory(
    EFaturaOptions options, IHostEnvironment host, IClock clock, ILogger<EFaturaDirectory> logger) : BackgroundService
{
    private sealed record Manifest(string Environment, string Kind, DateTimeOffset AsOf, string Sha256, int Users);
    private sealed record Mailbox(string Name, DateTimeOffset From, DateTimeOffset? Until, string? Title = null);
    private sealed record Snapshot(Manifest Metadata, Dictionary<string, List<Mailbox>> Entries, string Source, TimeSpan MaxAge);
    private volatile Snapshot? snapshot;
    private bool Local => host.IsDevelopment() || host.IsEnvironment("Demo");
    public bool HasVerifiedSnapshot => snapshot is { } s && Fresh(s);
    public bool Sandbox => Local && string.IsNullOrWhiteSpace(options.DirectoryPath) && !HasVerifiedSnapshot;
    public bool Ready => Sandbox || HasVerifiedSnapshot;
    public DateTimeOffset? AsOf => HasVerifiedSnapshot ? snapshot?.Metadata.AsOf : null;
    public string ActiveSource => HasVerifiedSnapshot ? snapshot!.Source : (Sandbox ? "Sandbox" : "Unavailable");
    public int ActiveUserCount => HasVerifiedSnapshot ? snapshot!.Entries.Count : 0;

    public void LoadLivePortalSnapshot(IReadOnlyList<LivePkEntry> entries, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var map = new Dictionary<string, List<Mailbox>>(StringComparer.Ordinal);
        foreach (var e in entries)
        {
            if (string.IsNullOrWhiteSpace(e.Identifier) || string.IsNullOrWhiteSpace(e.Alias)) continue;
            var id = e.Identifier.Trim();
            if (id.Length is not (10 or 11) || !id.All(char.IsAsciiDigit)) continue;
            var alias = e.Alias.Trim();
            if (!alias.StartsWith("urn:mail:", StringComparison.OrdinalIgnoreCase) || alias.Length > 200 || alias.Any(char.IsWhiteSpace))
                continue;
            if (!map.TryGetValue(id, out var list)) map[id] = list = [];
            list.Add(new Mailbox(alias, e.CreatedAt, null, e.Title));
        }

        if (map.Count == 0)
        {
            throw new InvalidDataException("GİB e-Fatura portalından geçerli INVOICE posta kutusu kaydı alınamadı.");
        }

        var meta = new Manifest(Local ? "Test" : "Production", "InvoicePK", asOf, new string('0', 64), map.Count);
        snapshot = new(meta, map, "GibPortalUserList", TimeSpan.FromHours(2));
        logger.LogInformation("GİB e-Fatura canlı PK listesi yüklendi: {Users} mükellef.", map.Count);
    }

    public Registration Resolve(string taxId, bool sandboxRegistered)
    {
        if (taxId == TaxIdentifier.AnonymousConsumer) return new(false, [], "Consumer", null);
        var data = snapshot;
        if (data is not null && Fresh(data))
        {
            var now = clock.UtcNow;
            if (data.Entries.TryGetValue(taxId, out var boxes))
            {
                var activeBoxes = boxes.Where(b => b.From <= now && (b.Until is null || b.Until > now)).ToList();
                var active = activeBoxes.Select(b => b.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                var title = activeBoxes.Select(b => b.Title).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
                return new(active.Length > 0, active, data.Source, data.Metadata.AsOf, title);
            }
            return new(false, [], data.Source, data.Metadata.AsOf);
        }

        if (Local && string.IsNullOrWhiteSpace(options.DirectoryPath))
            return new(sandboxRegistered, [], "Sandbox", null);

        throw new ProviderUnavailableException("Güncel e-Fatura posta kutusu listesi doğrulanamadı. Belge seçimi durduruldu.");
    }

    private bool Fresh(Snapshot s) => s.Metadata.AsOf <= clock.UtcNow.AddMinutes(2) && clock.UtcNow - s.Metadata.AsOf < s.MaxAge;
    private bool Fresh(Manifest m) => m.AsOf <= clock.UtcNow && clock.UtcNow - m.AsOf < TimeSpan.FromHours(1);

    public void ReloadSync()
    {
        if (string.IsNullOrWhiteSpace(options.DirectoryPath))
        {
            if (snapshot?.Source == "UserList") snapshot = null;
            return;
        }
        try
        {
            RefreshAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
            or XmlException or FormatException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            snapshot = null;
            logger.LogError("e-Fatura PK listesi yüklenemedi ({Type}). Otomatik seçim durduruldu.", e.GetType().Name);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            if (string.IsNullOrWhiteSpace(options.DirectoryPath))
            {
                if (snapshot?.Source == "UserList") snapshot = null;
                continue;
            }
            try
            {
                await RefreshAsync(stoppingToken);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
                or XmlException or FormatException or InvalidDataException or ArgumentException or InvalidOperationException)
            {
                snapshot = null;
                logger.LogError("e-Fatura PK listesi yüklenemedi ({Type}). Otomatik seçim durduruldu.", e.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task RefreshAsync(CancellationToken ct)
    {
        var folder = Path.GetFullPath(options.DirectoryPath, host.ContentRootPath);
        var meta = JsonSerializer.Deserialize<Manifest>(
            await File.ReadAllTextAsync(Path.Combine(folder, "pk.json"), ct), JsonSerializerOptions.Web);
        if (meta == null || meta.Kind != "InvoicePK" || meta.Environment != (Local ? "Test" : "Production")
            || !Fresh(meta) || meta.Users < 1 || meta.Sha256?.Length != 64 || !meta.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException();
        if (snapshot?.Metadata == meta) return;
        await using var file = new FileStream(Path.Combine(folder, "pk.xml"), FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete, 131072, FileOptions.SequentialScan);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, ct));
        if (!StringComparer.OrdinalIgnoreCase.Equals(hash, meta.Sha256)) throw new InvalidDataException();
        file.Position = 0;
        var entries = new Dictionary<string, List<Mailbox>>(StringComparer.Ordinal);
        using var reader = XmlReader.Create(file, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8_000_000_000
        });
        if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "UserList" || reader.IsEmptyElement)
            throw new InvalidDataException();
        reader.ReadStartElement();
        var users = 0;
        while (reader.MoveToContent() == XmlNodeType.Element)
        {
            ct.ThrowIfCancellationRequested();
            if (reader.LocalName != "User") throw new InvalidDataException();
            var user = (XElement)XNode.ReadFrom(reader);
            var ns = user.Name.Namespace;
            string Required(XElement x, string key) =>
                x.Elements(ns + key).SingleOrDefault()?.Value.Trim() is { Length: > 0 } v ? v : throw new InvalidDataException();
            var id = Required(user, "Identifier");
            if (id.Length is not (10 or 11) || !id.All(char.IsAsciiDigit)) throw new InvalidDataException();
            users++;
            var docs = user.Elements(ns + "Documents").Single().Elements(ns + "Document").ToList();
            if (docs.Count == 0) throw new InvalidDataException();
            foreach (var doc in docs)
            {
                var type = (string?)doc.Attribute("type");
                if (type == "DespatchAdvice") continue;
                if (type != "Invoice" || !doc.Elements(ns + "Alias").Any()) throw new InvalidDataException();
                foreach (var alias in doc.Elements(ns + "Alias"))
                {
                    var name = Required(alias, "Name");
                    if (!name.StartsWith("urn:mail:", StringComparison.OrdinalIgnoreCase) || name.Length > 200
                        || name.Any(char.IsWhiteSpace)) throw new InvalidDataException();
                    var from = Timestamp(Required(alias, "CreationTime"));
                    DateTimeOffset? until = alias.Element(ns + "DeletionTime") == null ? null : Timestamp(Required(alias, "DeletionTime"));
                    if (until < from) throw new InvalidDataException();
                    if (until <= clock.UtcNow) continue;
                    if (!entries.TryGetValue(id, out var list)) entries[id] = list = [];
                    list.Add(new Mailbox(name, from, until));
                }
            }
        }
        reader.ReadEndElement();
        if (reader.MoveToContent() != XmlNodeType.None || users != meta.Users || entries.Count == 0 || !Fresh(meta))
            throw new InvalidDataException();
        snapshot = new(meta, entries, "UserList", TimeSpan.FromHours(1));
    }

    private static DateTimeOffset Timestamp(string text)
    {
        var dt = XmlConvert.ToDateTime(text, XmlDateTimeSerializationMode.RoundtripKind);
        return dt.Kind == DateTimeKind.Unspecified
            ? new DateTimeOffset(dt, TimeSpan.FromHours(3)) : new DateTimeOffset(dt);
    }
}
