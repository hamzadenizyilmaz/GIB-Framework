using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GIBFramework.Base.Extensions;
using GIBFramework.DAL;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Services.Backup;

public sealed class BackupService(
    SqlConnectionFactory connections,
    BackupStorageAdapters adapters,
    IDataProtectionProvider dataProtection,
    DatabaseOptions dbOptions,
    EvidenceVaultOptions vaultOptions,
    JwtOptions jwt,
    IHostEnvironment env,
    IClock clock,
    ILogger<BackupService> logger)
{
    private static readonly byte[] LegacyMagic = "GFBAK1"u8.ToArray();
    private static readonly byte[] EncMagic = "GFBAK2"u8.ToArray();
    private const int LegacyIterations = 100_000;
    private const int KeyIterations = 600_000;
    private const int MinPassphraseLength = 12;

    private static readonly string[] RestorableSettings = ["timestamp.json"];
    private static readonly string[] SecuritySettings = ["ip-access.json", "outbound-network.json", "rule-reviews.json", "security-shield.json"];
    private const string TenantSecuritySettings = "tenant-ip-access/";

    private IDataProtector SecretProtector => dataProtection.CreateProtector("GIBFramework.BackupSecret.v1");

    public async Task<IReadOnlyList<BackupConfigView>> ListConfigsAsync(CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command("SELECT * FROM dbo.BackupConfigs ORDER BY IsDefault DESC, Name");
        var list = new List<BackupConfigView>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadConfig(r));
        return list;
    }

    public async Task<BackupConfigView> SaveConfigAsync(Guid? id, SaveBackupConfigRequest req, string actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationFailedException("BACKUP_NAME", "Yedek profili adı zorunludur.", []);

        var now = clock.UtcNow;
        if (!string.IsNullOrWhiteSpace(req.ScheduleCron) && BackupWorker.ParseScheduleInterval(req.ScheduleCron) is null)
            throw new ValidationFailedException("BACKUP_SCHEDULE", "Desteklenmeyen yedekleme aralığı.", []);
        adapters.AssertSecureTransport(req.Provider, req.Settings);
        if (!string.IsNullOrEmpty(req.EncryptionPassphrase) && req.EncryptionPassphrase.Length < MinPassphraseLength)
            throw new ValidationFailedException("BACKUP_PASSPHRASE_WEAK", $"Yedek parolası en az {MinPassphraseLength} karakter olmalıdır.", []);

        var stored = id is { } existingId ? await StoredSecretsAsync(existingId, ct) : null;
        var bundle = new SecretPayload(
            string.IsNullOrEmpty(req.SecretKeyOrPassword) ? stored?.SecretKeyOrPassword : req.SecretKeyOrPassword,
            string.IsNullOrEmpty(req.EncryptionPassphrase) ? stored?.EncryptionPassphrase : req.EncryptionPassphrase);
        if (req.EncryptArchive && string.IsNullOrEmpty(bundle.EncryptionPassphrase))
            throw PassphraseRequired();

        var configId = id ?? Guid.CreateVersion7(now);
        await using var conn = await connections.OpenSystemAsync(ct);
        if (req.IsDefault)
        {
            await using var clear = conn.Command("UPDATE dbo.BackupConfigs SET IsDefault = 0 WHERE Id <> @id");
            await clear.With("@id", configId).ExecuteNonQueryAsync(ct);
        }

        string? protectedSecrets = null;
        if (!string.IsNullOrEmpty(req.SecretKeyOrPassword) || !string.IsNullOrEmpty(req.EncryptionPassphrase))
        {
            protectedSecrets = SecretProtector.Protect(JsonSerializer.Serialize(bundle));
        }

        var settingsJson = JsonDefaults.Serialize(req.Settings);
        await using var cmd = conn.Command("""
            MERGE dbo.BackupConfigs WITH (HOLDLOCK) AS t
            USING (SELECT @id AS Id) AS s ON t.Id = s.Id
            WHEN MATCHED THEN UPDATE SET
                Name = @n, Provider = @p, IsEnabled = @en, IsDefault = @def, ScheduleCron = @cron,
                RetentionCount = @ret, IncludeDatabase = @idb, IncludeVault = @iv, IncludeConfig = @ic,
                EncryptArchive = @enc, SettingsJson = @sj,
                SecretsProtected = COALESCE(@sec, t.SecretsProtected),
                UpdatedAt = @at
            WHEN NOT MATCHED THEN INSERT
                (Id, Name, Provider, IsEnabled, IsDefault, ScheduleCron, RetentionCount, IncludeDatabase, IncludeVault, IncludeConfig,
                 EncryptArchive, SettingsJson, SecretsProtected, CreatedBy, UpdatedAt)
            VALUES
                (@id, @n, @p, @en, @def, @cron, @ret, @idb, @iv, @ic, @enc, @sj, @sec, @by, @at);
            SELECT * FROM dbo.BackupConfigs WHERE Id = @id;
            """);
        cmd.With("@id", configId).With("@n", req.Name.Trim()).With("@p", req.Provider.ToString())
            .With("@en", req.IsEnabled).With("@def", req.IsDefault).With("@cron", req.ScheduleCron?.Trim())
            .With("@ret", Math.Clamp(req.RetentionCount, 1, 365))
            .With("@idb", req.IncludeDatabase).With("@iv", req.IncludeVault).With("@ic", req.IncludeConfig)
            .With("@enc", req.EncryptArchive).WithMax("@sj", settingsJson).WithMax("@sec", protectedSecrets)
            .With("@by", actor).With("@at", now);

        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return ReadConfig(r);
    }

    public async Task<bool> DeleteConfigAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command("DELETE FROM dbo.BackupConfigs WHERE Id = @id");
        return await cmd.With("@id", id).ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task TestConfigAsync(Guid id, CancellationToken ct)
    {
        var (cfg, secrets) = await LoadConfigWithSecretsAsync(id, ct);
        await adapters.TestConnectionAsync(cfg.Provider, cfg.Settings, secrets.SecretKeyOrPassword, ct);
    }

    public async Task<IReadOnlyList<BackupRunView>> ListRunsAsync(CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command("SELECT TOP (100) * FROM dbo.BackupRuns ORDER BY StartedAt DESC");
        var list = new List<BackupRunView>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadRun(r));
        return list;
    }

    public async Task<BackupRunView> ExecuteBackupAsync(RunBackupRequest req, string actor, string kind, CancellationToken ct, string? fallbackPassphrase = null)
    {
        var started = clock.UtcNow;
        var runId = Guid.CreateVersion7(started);

        BackupConfigView cfg;
        SecretPayload? loaded;
        if (req.ConfigId is { } cid)
        {
            (cfg, loaded) = await LoadConfigAsync(cid, ct);
        }
        else
        {
            var all = await ListConfigsAsync(ct);
            if ((all.FirstOrDefault(c => c.IsDefault) ?? all.FirstOrDefault()) is { } existing)
                (cfg, loaded) = await LoadConfigAsync(existing.Id, ct);
            else
            {
                cfg = new BackupConfigView(Guid.Empty, "Varsayılan Yerel Disk", BackupProviderKind.LocalDisk, "Yerel Disk", true, true, null, 14, true, true, true, true,
                    new BackupConfigSettings(null, null, null, null, null, null, null, null, null, null, null, null, null), false, null, null, actor, started);
                loaded = new SecretPayload(null, null);
            }
        }

        var scope = string.IsNullOrWhiteSpace(req.Scope) ? "Full" : req.Scope.Trim();
        DateTimeOffset? sinceUtc = null;
        if (string.Equals(scope, "Incremental", StringComparison.OrdinalIgnoreCase))
        {
            var prevRuns = await ListRunsAsync(ct);
            scope = "Incremental";
            sinceUtc = prevRuns.Where(r => r.ConfigId == (cfg.Id == Guid.Empty ? null : cfg.Id)
                    && r.Status == "Succeeded" && r.Kind != "Restore" && r.Scope is "Full" or "Incremental"
                    && (cfg.Id == Guid.Empty || r.StartedAt >= cfg.UpdatedAt))
                .OrderByDescending(r => r.StartedAt).FirstOrDefault()?.StartedAt;
        }
        var includeDb = scope is "Full" or "Database" or "Incremental" && cfg.IncludeDatabase;
        var includeFiles = scope is "Full" or "Files" or "Incremental" && (cfg.IncludeVault || cfg.IncludeConfig);
        if (!includeDb && !includeFiles)
            throw new ValidationFailedException("BACKUP_SCOPE", "Seçilen kapsamda yedeklenecek kaynak yok.", []);
        var ext = cfg.EncryptArchive ? ".gfbak" : ".zip";
        var fileName = $"gibframework-{scope.ToLowerInvariant()}-{TurkeyTime.ToTurkey(started):yyyyMMdd-HHmmss}-{runId:N}{ext}";

        int tableCount = 0;
        long recordCount = 0;

        try
        {
            var secrets = loaded ?? throw SecretsUnreadable();
            var passphrase = new[] { req.EncryptionPassphrase, secrets.EncryptionPassphrase, fallbackPassphrase }.FirstOrDefault(p => !string.IsNullOrEmpty(p));
            if (cfg.EncryptArchive && passphrase is null)
                throw PassphraseRequired();

            byte[] archiveBytes;
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    if (includeDb)
                    {
                        (tableCount, recordCount) = await ExportDatabaseAsync(zip, sinceUtc, ct);
                    }

                    if (includeFiles)
                    {
                        if (cfg.IncludeVault)
                            await AddDirectoryAsync(zip, ResolvePath(vaultOptions.RootPath), "vault", sinceUtc, ct);
                        if (cfg.IncludeConfig)
                            await AddConfigFilesAsync(zip, sinceUtc, ct);
                    }

                    if (includeDb && tableCount == 0)
                        throw new ValidationFailedException("BACKUP_NO_TABLES", "Veritabanı yedeğinde tablo bulunamadı.", []);
                    if (ms.Length == 0)
                        throw new ValidationFailedException("BACKUP_EMPTY", "Yedek içeriği boş.", []);

                    var metaEntry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                    await using var mw = new StreamWriter(metaEntry.Open(), Encoding.UTF8);
                    await mw.WriteAsync(JsonSerializer.Serialize(new
                    {
                        version = typeof(BackupService).Assembly.GetName().Version?.ToString(3),
                        createdAt = started,
                        createdBy = actor,
                        scope,
                        tableCount,
                        recordCount,
                        encrypted = cfg.EncryptArchive,
                    }, new JsonSerializerOptions { WriteIndented = true }));
                }

                archiveBytes = ms.ToArray();
            }

            if (cfg.EncryptArchive)
            {
                archiveBytes = Encrypt(archiveBytes, passphrase!);
            }

            var sha = Hashing.Sha256Hex(archiveBytes);
            var remoteKey = await adapters.UploadAsync(cfg.Provider, cfg.Settings, secrets.SecretKeyOrPassword, fileName, archiveBytes, ct);

            await RecordRunAsync(runId, cfg.Id == Guid.Empty ? null : cfg.Id, cfg.Name, cfg.Provider.ToString(), kind, scope,
                "Succeeded", fileName, remoteKey, archiveBytes.LongLength, sha, cfg.EncryptArchive, tableCount, recordCount,
                $"{tableCount} tablo, {recordCount} kayıt yedeklendi.", null, actor, started, clock.UtcNow, ct);
            await UpdateConfigLastRunAsync(cfg.Id, "Succeeded", clock.UtcNow, ct);
            await ApplyRetentionAsync(cfg, secrets.SecretKeyOrPassword, ct);
            return await GetRunAsync(runId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Yedekleme başarısız oldu.");
            await RecordRunAsync(runId, cfg.Id == Guid.Empty ? null : cfg.Id, cfg.Name, cfg.Provider.ToString(), kind, scope,
                "Failed", fileName, null, 0, null, cfg.EncryptArchive, tableCount, recordCount,
                null, ex.Message, actor, started, clock.UtcNow, CancellationToken.None);
            await UpdateConfigLastRunAsync(cfg.Id, "Failed", clock.UtcNow, CancellationToken.None);
            throw;
        }
    }

    public async Task<(byte[] Data, string FileName)> DownloadRunAsync(Guid runId, CancellationToken ct)
    {
        var run = await GetRunAsync(runId, ct);
        if (string.IsNullOrWhiteSpace(run.RemoteKey))
            throw new NotFoundException("Yedek dosyası konumu bulunamadı.");

        if (!Enum.TryParse<BackupProviderKind>(run.Provider, out var provider))
            provider = BackupProviderKind.LocalDisk;

        BackupConfigSettings settings = new(null, null, null, null, null, null, null, null, null, null, null, null, null);
        SecretPayload secrets = new(null, null);
        if (run.ConfigId is { } cid)
        {
            (var cfg, secrets) = await LoadConfigWithSecretsAsync(cid, ct);
            settings = cfg.Settings;
        }

        var data = await adapters.DownloadAsync(provider, settings, secrets.SecretKeyOrPassword, run.RemoteKey, ct);
        if (!string.IsNullOrWhiteSpace(run.Sha256))
        {
            var actualSha = Hashing.Sha256Hex(data);
            if (!string.Equals(actualSha, run.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new ValidationFailedException("BACKUP_INTEGRITY_FAILED", "Yedek arşivi bütünlük doğrulaması (SHA-256) başarısız; dosya bozulmuş veya değiştirilmiş olabilir.", []);
            }
        }
        return (data, run.FileName);
    }

    public async Task<BackupRunView> RestoreFromRunAsync(Guid runId, RestoreBackupRequest req, string actor, CancellationToken ct)
    {
        var (data, fileName) = await DownloadRunAsync(runId, ct);
        var run = await GetRunAsync(runId, ct);
        string? configPass = null;
        if (run.ConfigId is { } cid)
        {
            var (_, sec) = await LoadConfigWithSecretsAsync(cid, ct);
            configPass = sec.EncryptionPassphrase;
        }
        var pass = !string.IsNullOrEmpty(req.EncryptionPassphrase) ? req.EncryptionPassphrase : configPass;
        return await RestoreBytesAsync(data, fileName, req, pass, actor, ct);
    }

    public async Task<BackupRunView> RestoreBytesAsync(byte[] rawBytes, string fileName, RestoreBackupRequest req, string? fallbackPass, string actor, CancellationToken ct)
    {
        var started = clock.UtcNow;
        var runId = Guid.CreateVersion7(started);
        var scope = string.IsNullOrWhiteSpace(req.Scope) ? "Full" : req.Scope.Trim();

        try
        {
            var zipBytes = IsEncrypted(rawBytes) ? DecryptArchive(rawBytes, req.EncryptionPassphrase, fallbackPass) : rawBytes;

            int restoredTables = 0;
            long restoredRows = 0;
            using var ms = new MemoryStream(zipBytes);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);

            ValidateArchiveSafety(zip);
            if (scope is not ("Full" or "Database" or "Files"))
                throw new ValidationFailedException("RESTORE_SCOPE", "Geçersiz geri yükleme kapsamı.", []);
            if (scope is "Full" or "Database" && !req.ConfirmMerge)
                throw new ValidationFailedException("RESTORE_MERGE_CONFIRMATION",
                    "Mevcut kayıtlar korunur ve yalnızca eksik kayıtlar eklenir. Belge arşivindeki dosyalar korunur. Güvenlik ayarları yalnızca ayrıca seçilirse değiştirilir. Birleştirmeyi onaylayın.", []);

            if (!string.IsNullOrWhiteSpace(dbOptions.ConnectionString) && scope is "Full" or "Database")
            {
                await ExecuteBackupAsync(new RunBackupRequest(null, "Full", null), $"{actor} (PreRestore)", "PreRestore", ct,
                    string.IsNullOrEmpty(req.EncryptionPassphrase) ? fallbackPass : req.EncryptionPassphrase);
            }

            if (scope is "Full" or "Database")
            {
                (restoredTables, restoredRows) = await RestoreDatabaseAsync(zip, req.RestoreAuditEvents, ct);
            }

            IReadOnlyList<string> skipped = [];
            if (scope is "Full" or "Files")
            {
                skipped = await RestoreFilesAsync(zip, req.RestoreSecuritySettings, ct);
            }

            await RecordRunAsync(runId, null, "Geri Yükleme", "Restore", "Restore", scope, "Succeeded", fileName, null,
                rawBytes.LongLength, Hashing.Sha256Hex(rawBytes), IsEncrypted(rawBytes), restoredTables, restoredRows,
                $"{restoredTables} tablo, {restoredRows} yeni kayıt eklendi. Mevcut kayıtlar korundu.{(skipped.Count == 0 ? string.Empty : $" Geri yüklenmeyen ayar dosyaları: {string.Join(", ", skipped.Take(10))}.")}", null, actor, started, clock.UtcNow, ct);
            return await GetRunAsync(runId, ct);
        }
        catch (CryptographicException)
        {
            throw new ValidationFailedException("BACKUP_DECRYPT_FAILED", "Yedek şifresi çözülemedi; şifreleme parolasını kontrol edin.", []);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            await RecordRunAsync(runId, null, "Geri Yükleme", "Restore", "Restore", scope, "Failed", fileName, null,
                rawBytes.LongLength, null, IsEncrypted(rawBytes), 0, 0, null, ex.Message, actor, started, clock.UtcNow, CancellationToken.None);
            throw;
        }
    }

    private async Task<(int Tables, long Rows)> ExportDatabaseAsync(ZipArchive zip, DateTimeOffset? sinceUtc, CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        var tables = await ListTablesParentsFirstAsync(conn, ct);
        tables.Remove("BackupRuns");
        tables.Reverse();

        long totalRows = 0;
        foreach (var table in tables)
        {
            var rows = new List<Dictionary<string, object?>>();
            var qTable = $"[dbo].[{table.Replace("]", "]]", StringComparison.Ordinal)}]";
            var incCol = sinceUtc is null ? null : await ResolveIncrementalColumnAsync(conn, table, ct);
            var sql = incCol is null ? $"SELECT * FROM {qTable}" : $"SELECT * FROM {qTable} WHERE [{incCol}] >= @since";
            await using var cmd = new SqlCommand(sql, conn)
            {
                CommandTimeout = dbOptions.CommandTimeoutSeconds,
            };
            if (incCol is not null && sinceUtc is { } st) cmd.With("@since", st);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var row = new Dictionary<string, object?>(r.FieldCount, StringComparer.Ordinal);
                for (var i = 0; i < r.FieldCount; i++)
                {
                    var name = r.GetName(i);
                    if (r.IsDBNull(i)) { row[name] = null; continue; }
                    var val = r.GetValue(i);
                    row[name] = val switch
                    {
                        byte[] bytes => "b64:" + Convert.ToBase64String(bytes),
                        _ => val,
                    };
                }
                rows.Add(row);
                totalRows++;
            }

            var entry = zip.CreateEntry($"db/{table}.json", CompressionLevel.Optimal);
            await using var s = entry.Open();
            await JsonSerializer.SerializeAsync(s, rows, cancellationToken: ct);
        }

        return (tables.Count, totalRows);
    }

    private async Task<(int Tables, long Rows)> RestoreDatabaseAsync(ZipArchive zip, bool restoreAudit, CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        var order = await ListTablesParentsFirstAsync(conn, ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        var tableCount = 0;
        long totalRows = 0;
        foreach (var table in order)
        {
            if (table is "BackupRuns" or "SchemaInfo" or "TaxOffices" or "Locations" || (table == "AuditEvents" && !restoreAudit)) continue;
            if (zip.GetEntry($"db/{table}.json") is not { } entry) continue;

            await using var stream = entry.Open();
            var rows = await JsonSerializer.DeserializeAsync<List<Dictionary<string, JsonElement>>>(stream, cancellationToken: ct);
            if (rows is not { Count: > 0 }) continue;

            var cols = await GetWritableColumnsAsync(conn, tx, table, ct);
            var pkCols = await GetPrimaryKeysAsync(conn, tx, table, ct);
            if (pkCols.Count == 0) continue;

            tableCount++;
            var keepIdentity = cols.Any(c => c.IsIdentity && pkCols.Contains(c.Name));
            var qTable = $"[dbo].{Quote(table)}";
            try
            {
                foreach (var row in rows)
                {
                    if (!pkCols.All(row.ContainsKey)) continue;
                    var insertCols = cols.Where(c => row.ContainsKey(c.Name) && (!c.IsIdentity || keepIdentity)).ToList();
                    await using var cmd = new SqlCommand($"""
                        IF NOT EXISTS (SELECT 1 FROM {qTable} WHERE {string.Join(" AND ", pkCols.Select((k, n) => $"{Quote(k)} = @k{n}"))})
                        BEGIN
                            {(keepIdentity ? $"SET IDENTITY_INSERT {qTable} ON;" : string.Empty)}
                            INSERT INTO {qTable} ({string.Join(", ", insertCols.Select(c => Quote(c.Name)))}) VALUES ({string.Join(", ", insertCols.Select((_, n) => $"@p{n}"))});
                            {(keepIdentity ? $"SET IDENTITY_INSERT {qTable} OFF;" : string.Empty)}
                            SELECT 1;
                        END
                        ELSE SELECT 0;
                        """, conn, tx) { CommandTimeout = dbOptions.CommandTimeoutSeconds };
                    for (var n = 0; n < pkCols.Count; n++) AddValue(cmd, $"@k{n}", row[pkCols[n]], cols.First(c => c.Name == pkCols[n]));
                    for (var n = 0; n < insertCols.Count; n++) AddValue(cmd, $"@p{n}", row[insertCols[n].Name], insertCols[n]);
                    totalRows += Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            catch (SqlException ex) when (ex.Number is 229 or 1088)
            {
                throw new ValidationFailedException("BACKUP_RESTORE_PERMISSION",
                    "Uygulamanın SQL hesabı veritabanı geri yüklemesi için yetkili değil. Hiçbir kayıt değiştirilmedi. Geri yüklemeyi yetkili bir bağlantıyla yapın.", [table]);
            }
            catch (SqlException ex) when (ex.Number is 547 or 2601 or 2627 or 515 or 33504)
            {
                logger.LogWarning(ex, "Geri yükleme {Table} tablosunda durdu ve geri alındı.", table);
                throw new ConflictException("BACKUP_RESTORE_CONFLICT",
                    $"Yedekteki '{table}' kaydı mevcut verilerle çelişiyor (ilişkili kayıt eksik veya aynı benzersiz değer başka kayıtta). Hiçbir veritabanı kaydı değiştirilmedi.");
            }
        }

        await tx.CommitAsync(ct);
        return (tableCount, totalRows);
    }

    private static string Quote(string name) => $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]";

    private static void AddValue(SqlCommand cmd, string name, JsonElement value, ColMeta column)
    {
        if (column.Type is "varbinary" or "binary")
        {
            var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            cmd.Parameters.Add(name, System.Data.SqlDbType.VarBinary, -1).Value =
                text is null ? DBNull.Value : Convert.FromBase64String(text.StartsWith("b64:", StringComparison.Ordinal) ? text[4..] : text);
            return;
        }

        cmd.Parameters.Add(name, System.Data.SqlDbType.NVarChar, -1).Value = value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => DBNull.Value,
            JsonValueKind.String => value.GetString()!,
            JsonValueKind.True => "1",
            JsonValueKind.False => "0",
            _ => value.GetRawText(),
        };
    }

    private static async Task<List<string>> ListTablesParentsFirstAsync(SqlConnection conn, CancellationToken ct)
    {
        var parents = new SortedDictionary<string, HashSet<string>>(StringComparer.Ordinal);
        await using (var cmd = conn.Command("""
            SELECT t.name, OBJECT_NAME(f.referenced_object_id) AS Parent
            FROM sys.tables t LEFT JOIN sys.foreign_keys f ON f.parent_object_id = t.object_id AND f.referenced_object_id <> t.object_id
            WHERE t.schema_id = SCHEMA_ID('dbo')
            """))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                if (!parents.TryGetValue(r.GetString(0), out var set)) parents[r.GetString(0)] = set = [];
                if (!r.IsDBNull(1)) set.Add(r.GetString(1));
            }
        }

        var ordered = new List<string>();
        while (parents.Count > 0)
        {
            var ready = parents.Where(p => p.Value.All(x => !parents.ContainsKey(x))).Select(p => p.Key).ToList();
            if (ready.Count == 0) ready = [.. parents.Keys];
            ordered.AddRange(ready);
            ready.ForEach(name => parents.Remove(name));
        }

        return ordered;
    }

    private sealed record ColMeta(string Name, bool IsIdentity, string Type);

    private static async Task<List<ColMeta>> GetWritableColumnsAsync(SqlConnection conn, SqlTransaction tx, string table, CancellationToken ct)
    {
        var list = new List<ColMeta>();
        await using var cmd = conn.Command("""
            SELECT c.name, c.is_identity, TYPE_NAME(c.system_type_id)
            FROM sys.columns c
            JOIN sys.tables t ON c.object_id = t.object_id
            WHERE t.schema_id = SCHEMA_ID('dbo') AND t.name = @t AND c.is_computed = 0
              AND TYPE_NAME(c.user_type_id) <> 'timestamp'
            ORDER BY c.column_id
            """);
        cmd.Transaction = tx;
        cmd.With("@t", table);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new ColMeta(r.GetString(0), r.GetBoolean(1), r.GetString(2)));
        return list;
    }

    private static async Task<List<string>> GetPrimaryKeysAsync(SqlConnection conn, SqlTransaction tx, string table, CancellationToken ct)
    {
        var list = new List<string>();
        await using var cmd = conn.Command("""
            SELECT c.name
            FROM sys.indexes i
            JOIN sys.index_columns ic ON i.object_id = ic.object_id AND i.index_id = ic.index_id
            JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
            JOIN sys.tables t ON i.object_id = t.object_id
            WHERE i.is_primary_key = 1 AND t.schema_id = SCHEMA_ID('dbo') AND t.name = @t
            ORDER BY ic.key_ordinal
            """);
        cmd.Transaction = tx;
        cmd.With("@t", table);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(r.GetString(0));
        return list;
    }

    private static async Task<string?> ResolveIncrementalColumnAsync(SqlConnection conn, string table, CancellationToken ct)
    {
        await using var cmd = conn.Command("""
            SELECT TOP 1 c.name FROM sys.columns c
            JOIN sys.tables t ON c.object_id = t.object_id
            WHERE t.schema_id = SCHEMA_ID('dbo') AND t.name = @t
              AND c.name IN (N'UpdatedAt', N'CreatedAt', N'TimestampUtc', N'OrderedAt', N'ReceivedAt', N'StartedAt')
            ORDER BY CASE c.name WHEN N'UpdatedAt' THEN 1 WHEN N'CreatedAt' THEN 2 ELSE 3 END
            """);
        cmd.With("@t", table);
        return (string?)await cmd.ExecuteScalarAsync(ct);
    }

    private async Task AddDirectoryAsync(ZipArchive zip, string sourceDir, string prefix, DateTimeOffset? sinceUtc, CancellationToken ct)
    {
        if (!Directory.Exists(sourceDir)) return;
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            if (sinceUtc is { } st && File.GetLastWriteTimeUtc(file) < st.UtcDateTime) continue;
            var rel = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
            var entry = zip.CreateEntry($"{prefix}/{rel}", CompressionLevel.Optimal);
            await using var dst = entry.Open();
            await using var src = File.OpenRead(file);
            await src.CopyToAsync(dst, ct);
        }
    }

    private async Task AddConfigFilesAsync(ZipArchive zip, DateTimeOffset? sinceUtc, CancellationToken ct)
    {
        var appData = Path.Combine(env.ContentRootPath, "App_Data");
        if (Directory.Exists(appData))
        {
            foreach (var file in Directory.EnumerateFiles(appData, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(appData, file).Replace('\\', '/');
                if (rel.StartsWith("backups/", StringComparison.OrdinalIgnoreCase)) continue;
                if (sinceUtc is { } st && File.GetLastWriteTimeUtc(file) < st.UtcDateTime) continue;
                var entry = zip.CreateEntry($"appdata/{rel}", CompressionLevel.Optimal);
                await using var dst = entry.Open();
                await using var src = File.OpenRead(file);
                await src.CopyToAsync(dst, ct);
            }
        }
    }

    private async Task<IReadOnlyList<string>> RestoreFilesAsync(ZipArchive zip, bool restoreSecuritySettings, CancellationToken ct)
    {
        var skipped = new List<string>();
        var vaultRoot = Path.GetFullPath(ResolvePath(vaultOptions.RootPath)).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var appDataRoot = Path.GetFullPath(Path.Combine(env.ContentRootPath, "App_Data")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            string? target = null;
            if (entry.FullName.StartsWith("vault/", StringComparison.OrdinalIgnoreCase))
            {
                var cand = Path.GetFullPath(Path.Combine(vaultRoot, entry.FullName[6..]));
                if (cand.StartsWith(vaultRoot, StringComparison.OrdinalIgnoreCase)) target = cand;
            }
            else if (entry.FullName.StartsWith("appdata/", StringComparison.OrdinalIgnoreCase))
            {
                if (!IsRestorableSetting(entry.FullName[8..], restoreSecuritySettings))
                {
                    if (!entry.FullName.StartsWith("appdata/pdf-work/", StringComparison.OrdinalIgnoreCase)) skipped.Add(entry.FullName[8..]);
                    continue;
                }

                var cand = Path.GetFullPath(Path.Combine(appDataRoot, entry.FullName[8..]));
                if (cand.StartsWith(appDataRoot, StringComparison.OrdinalIgnoreCase)) target = cand;
            }

            if (target is null) continue;
            var archived = target.StartsWith(vaultRoot, StringComparison.OrdinalIgnoreCase);
            if (archived && File.Exists(target)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var src = entry.Open();
            await using (var dst = File.Create(target))
            {
                await src.CopyToAsync(dst, ct);
            }

            if (archived) File.SetAttributes(target, FileAttributes.ReadOnly);
        }

        return skipped;
    }

    internal static bool IsRestorableSetting(string relativePath, bool includeSecurity)
    {
        var path = relativePath.Replace('\\', '/');
        if (RestorableSettings.Contains(path, StringComparer.OrdinalIgnoreCase)) return true;
        return includeSecurity && (SecuritySettings.Contains(path, StringComparer.OrdinalIgnoreCase)
            || (path.StartsWith(TenantSecuritySettings, StringComparison.OrdinalIgnoreCase)
                && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                && Guid.TryParse(path[TenantSecuritySettings.Length..^5], out _)));
    }

    private async Task ApplyRetentionAsync(BackupConfigView cfg, string? secret, CancellationToken ct)
    {
        if (cfg.Id == Guid.Empty) return;
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command("SELECT Id, RemoteKey FROM dbo.BackupRuns WHERE ConfigId = @c AND Status = 'Succeeded' AND Kind <> 'Restore' AND RemoteKey IS NOT NULL ORDER BY StartedAt DESC");
        cmd.With("@c", cfg.Id);
        var items = new List<(Guid Id, string RemoteKey)>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct)) items.Add((r.GetGuid(0), r.GetString(1)));
        }

        foreach (var stale in items.Skip(cfg.RetentionCount))
        {
            try
            {
                await adapters.DeleteAsync(cfg.Provider, cfg.Settings, secret, stale.RemoteKey, ct);
                await using var clear = conn.Command("UPDATE dbo.BackupRuns SET RemoteKey = NULL WHERE Id = @id AND RemoteKey = @key");
                await clear.With("@id", stale.Id).With("@key", stale.RemoteKey).ExecuteNonQueryAsync(ct);
            }
            catch (Exception ex) { logger.LogDebug(ex, "Eski yedek silinemedi ({Key}).", stale.RemoteKey); }
        }
    }

    private const int MaxRestoreEntries = 20_000;
    private const long MaxRestoreUncompressedBytes = 512L * 1024 * 1024;

    internal static void ValidateArchiveSafety(ZipArchive zip)
    {
        if (zip.Entries.Count > MaxRestoreEntries)
            throw new ValidationFailedException("BACKUP_ARCHIVE_TOO_MANY_ENTRIES", $"Yedek arşivi izin verilen dosya sınırını ({MaxRestoreEntries}) aşıyor.", []);

        var manifest = zip.GetEntry("manifest.json");
        if (manifest is null)
            throw new ValidationFailedException("BACKUP_MANIFEST_MISSING", "Geçersiz yedek arşivi: manifest.json bulunamadı.", []);

        long totalUncompressed = 0;
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(entry.FullName))
                throw new ValidationFailedException("BACKUP_PATH_TRAVERSAL", $"Güvenli olmayan arşiv yolu reddedildi: {entry.FullName}", []);

            totalUncompressed += Math.Max(0L, entry.Length);
            if (totalUncompressed > MaxRestoreUncompressedBytes)
                throw new ValidationFailedException("BACKUP_ZIP_BOMB_LIMIT", "Yedek arşivinin açılmış toplam boyutu güvenlik sınırını (512 MB) aşıyor.", []);
        }

        try
        {
            using var s = manifest.Open();
            using var doc = JsonDocument.Parse(s);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("version", out _))
                throw new ValidationFailedException("BACKUP_MANIFEST_INVALID", "Yedek arşivi manifest.json şeması geçersiz.", []);
        }
        catch (JsonException)
        {
            throw new ValidationFailedException("BACKUP_MANIFEST_INVALID", "Yedek arşivi manifest.json çözümlenemedi.", []);
        }
    }

    private static ValidationFailedException PassphraseRequired() =>
        new("BACKUP_PASSPHRASE_REQUIRED", "Şifreli yedek için bir yedek parolası tanımlayın. Parolayı sunucunun dışında, güvenli bir yerde saklayın.", []);

    private byte[] DecryptArchive(byte[] archive, string? passphrase, string? profilePassphrase)
    {
        if (!string.IsNullOrEmpty(passphrase)) return Decrypt(archive, passphrase);
        if (!IsLegacy(archive))
            return !string.IsNullOrEmpty(profilePassphrase) ? Decrypt(archive, profilePassphrase) : throw PassphraseRequired();

        try
        {
            return Decrypt(archive, string.IsNullOrEmpty(profilePassphrase) ? jwt.SigningKey : profilePassphrase);
        }
        catch (AuthenticationTagMismatchException) when (!string.IsNullOrEmpty(profilePassphrase))
        {
            return Decrypt(archive, jwt.SigningKey);
        }
    }

    private static bool IsLegacy(byte[] data) => data.AsSpan().StartsWith(LegacyMagic);

    internal static bool IsEncrypted(byte[] data) => data.AsSpan().StartsWith(EncMagic) || IsLegacy(data);

    internal static byte[] Encrypt(byte[] plain, string passphrase)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, KeyIterations, HashAlgorithmName.SHA256, 32);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        var output = new byte[EncMagic.Length + salt.Length + nonce.Length + tag.Length + cipher.Length];
        var offset = 0;
        Buffer.BlockCopy(EncMagic, 0, output, offset, EncMagic.Length); offset += EncMagic.Length;
        Buffer.BlockCopy(salt, 0, output, offset, salt.Length); offset += salt.Length;
        Buffer.BlockCopy(nonce, 0, output, offset, nonce.Length); offset += nonce.Length;
        Buffer.BlockCopy(tag, 0, output, offset, tag.Length); offset += tag.Length;
        Buffer.BlockCopy(cipher, 0, output, offset, cipher.Length);
        return output;
    }

    internal static byte[] Decrypt(byte[] packed, string passphrase)
    {
        if (packed.Length < EncMagic.Length + 44) throw new CryptographicException("Bozuk yedek dosyası.");
        var span = packed.AsSpan(EncMagic.Length);
        var salt = span[..16];
        var nonce = span.Slice(16, 12);
        var tag = span.Slice(28, 16);
        var cipher = span[44..];
        var key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, IsLegacy(packed) ? LegacyIterations : KeyIterations, HashAlgorithmName.SHA256, 32);
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }

    private string ResolvePath(string p) => Path.IsPathRooted(p) ? p : Path.Combine(env.ContentRootPath, p);

    private static ValidationFailedException SecretsUnreadable() =>
        new("BACKUP_SECRET_UNREADABLE", "Yedek profilinin kayıtlı parolası çözülemedi. Profili açıp bağlantı ve yedek parolalarını yeniden girin.", []);

    private async Task<(BackupConfigView Config, SecretPayload Secrets)> LoadConfigWithSecretsAsync(Guid id, CancellationToken ct)
    {
        var (config, secrets) = await LoadConfigAsync(id, ct);
        return (config, secrets ?? throw SecretsUnreadable());
    }

    private async Task<(BackupConfigView Config, SecretPayload? Secrets)> LoadConfigAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command("SELECT * FROM dbo.BackupConfigs WHERE Id = @id");
        cmd.With("@id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new NotFoundException("Yedekleme profili bulunamadı.");
        var cfg = ReadConfig(r);
        return (cfg, r.GetNullableString("SecretsProtected") is { Length: > 0 } text ? Unprotect(text) : new SecretPayload(null, null));
    }

    private async Task<SecretPayload?> StoredSecretsAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command("SELECT SecretsProtected FROM dbo.BackupConfigs WHERE Id = @id");
        return await cmd.With("@id", id).ExecuteScalarAsync(ct) is string { Length: > 0 } text ? Unprotect(text) : null;
    }

    private SecretPayload? Unprotect(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<SecretPayload>(SecretProtector.Unprotect(text));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private async Task RecordRunAsync(Guid id, Guid? cfgId, string cfgName, string provider, string kind, string scope, string status,
        string fileName, string? remoteKey, long size, string? sha, bool encrypted, int tableCount, long recordCount,
        string? details, string? error, string actor, DateTimeOffset started, DateTimeOffset? completed, CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command("""
            INSERT dbo.BackupRuns (Id, ConfigId, ConfigName, Provider, Kind, Scope, Status, FileName, RemoteKey, SizeBytes, Sha256,
                                   Encrypted, TableCount, RecordCount, Details, ErrorMessage, CreatedBy, StartedAt, CompletedAt)
            VALUES (@id, @cid, @cn, @p, @k, @sc, @st, @fn, @rk, @sz, @sha, @enc, @tc, @rc, @det, @err, @by, @sa, @ca);
            """);
        await cmd.With("@id", id).With("@cid", cfgId).With("@cn", cfgName).With("@p", provider).With("@k", kind)
            .With("@sc", scope).With("@st", status).With("@fn", fileName).With("@rk", remoteKey).With("@sz", size)
            .With("@sha", sha).With("@enc", encrypted).With("@tc", tableCount).With("@rc", recordCount)
            .With("@det", details).With("@err", error?.Length > 990 ? error[..990] : error)
            .With("@by", actor).With("@sa", started).With("@ca", completed).ExecuteNonQueryAsync(ct);
    }

    private async Task UpdateConfigLastRunAsync(Guid configId, string status, DateTimeOffset at, CancellationToken ct)
    {
        if (configId == Guid.Empty) return;
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command("UPDATE dbo.BackupConfigs SET LastRunAt = @at, LastStatus = @st WHERE Id = @id");
        await cmd.With("@id", configId).With("@st", status).With("@at", at).ExecuteNonQueryAsync(ct);
    }

    private async Task<BackupRunView> GetRunAsync(Guid runId, CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command("SELECT * FROM dbo.BackupRuns WHERE Id = @id");
        cmd.With("@id", runId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new NotFoundException("Yedekleme kaydı bulunamadı.");
        return ReadRun(r);
    }

    private BackupConfigView ReadConfig(SqlDataReader r)
    {
        var provider = Enum.TryParse<BackupProviderKind>(r.Get<string>("Provider"), out var p) ? p : BackupProviderKind.LocalDisk;
        var settings = JsonDefaults.Deserialize<BackupConfigSettings>(r.Get<string>("SettingsJson"));
        return new BackupConfigView(
            r.Get<Guid>("Id"),
            r.Get<string>("Name"),
            provider,
            BackupProviderCatalog.LabelOf(provider),
            r.Get<bool>("IsEnabled"),
            r.Get<bool>("IsDefault"),
            r.GetNullableString("ScheduleCron"),
            r.Get<int>("RetentionCount"),
            r.Get<bool>("IncludeDatabase"),
            r.Get<bool>("IncludeVault"),
            r.Get<bool>("IncludeConfig"),
            r.Get<bool>("EncryptArchive"),
            settings,
            !string.IsNullOrEmpty(r.GetNullableString("SecretsProtected")),
            r.GetNullableDateTimeOffset("LastRunAt"),
            r.GetNullableString("LastStatus"),
            r.Get<string>("CreatedBy"),
            r.Get<DateTimeOffset>("UpdatedAt"),
            r.GetNullableString("SecretsProtected") is { Length: > 0 } text && !string.IsNullOrEmpty(Unprotect(text)?.EncryptionPassphrase));
    }

    private static BackupRunView ReadRun(SqlDataReader r) => new(
        r.Get<Guid>("Id"),
        r.GetNullableGuid("ConfigId"),
        r.Get<string>("ConfigName"),
        r.Get<string>("Provider"),
        r.Get<string>("Kind"),
        r.Get<string>("Scope"),
        r.Get<string>("Status"),
        r.Get<string>("FileName"),
        r.GetNullableString("RemoteKey"),
        r.Get<long>("SizeBytes"),
        r.GetNullableString("Sha256"),
        r.Get<bool>("Encrypted"),
        r.Get<int>("TableCount"),
        r.Get<long>("RecordCount"),
        r.GetNullableString("Details"),
        r.GetNullableString("ErrorMessage"),
        r.Get<string>("CreatedBy"),
        r.Get<DateTimeOffset>("StartedAt"),
        r.GetNullableDateTimeOffset("CompletedAt"));

    private sealed record SecretPayload(string? SecretKeyOrPassword, string? EncryptionPassphrase);
}
