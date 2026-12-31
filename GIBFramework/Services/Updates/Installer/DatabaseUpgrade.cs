using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Services.Updates.Installer;

public interface IDatabaseUpgrade
{
    Task<string?> CheckAsync(CancellationToken ct);

    Task<DatabaseIdentity> IdentifyAsync(CancellationToken ct);

    Task<string> BackupAsync(string name, CancellationToken ct);

    Task ApplyAsync(string script, CancellationToken ct);
}

public sealed partial class SqlDatabaseUpgrade(string? connectionString, string? backupDirectory, Action<string> log) : IDatabaseUpgrade
{
    private const int LongCommandSeconds = 3600;

    public static string? ResolveConnection(UpdaterConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!string.IsNullOrWhiteSpace(config.DatabaseConnection)) return config.DatabaseConnection;
        try
        {
            return ReadSiteConnection(config.SiteRoot);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new UpdateException("UPDATE_CONFIG_INVALID", "Sitenin appsettings.json veya web.config dosyası okunamadı.", ex);
        }
    }

    private static string? ReadSiteConnection(string siteRoot)
    {
        var webConfig = Path.Combine(siteRoot, "web.config");
        var variables = File.Exists(webConfig)
            ? XDocument.Load(webConfig).Descendants("environmentVariable").Where(v => v.Attribute("name") is not null)
                .GroupBy(v => v.Attribute("name")!.Value.Replace("__", ":", StringComparison.Ordinal), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Last().Attribute("value")?.Value, StringComparer.OrdinalIgnoreCase)
            : [];
        var environment = variables.GetValueOrDefault("ASPNETCORE_ENVIRONMENT") ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production";
        return new ConfigurationBuilder().SetBasePath(siteRoot)
            .AddJsonFile("appsettings.json", optional: true).AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables().AddInMemoryCollection(variables).Build()["ConnectionStrings:GibFramework"];
    }

    public async Task<string?> CheckAsync(CancellationToken ct)
    {
        try
        {
            await using var connection = await OpenAsync(ct);
            var missing = await ScalarAsync(connection, """
                SELECT STRING_AGG(p.name, ', ') FROM (VALUES ('ALTER'), ('ALTER ANY SECURITY POLICY'), ('CREATE TABLE'), ('CREATE FUNCTION'), ('BACKUP DATABASE')) AS p(name)
                 WHERE ISNULL(HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', p.name), 0) = 0;
                """, ct) as string;
            return missing is null ? null : $"Veritabanı hesabında eksik yetki var: {missing}. updater.json içinde güncellemeye özel, db_owner yetkili bir databaseConnection tanımlayın; sitenin kendi hesabına db_owner rolü vermeyin.";
        }
        catch (UpdateException ex)
        {
            return ex.Message;
        }
        catch (SqlException ex)
        {
            return $"Güncelleme hesabı veritabanına bağlanamadı (SQL {ex.Number}). Gerekirse updater.json içinde databaseConnection tanımlayın.";
        }
    }

    public async Task<DatabaseIdentity> IdentifyAsync(CancellationToken ct)
    {
        try
        {
            await using var connection = await OpenAsync(ct);
            return await DatabaseIdentity.ReadAsync(connection, ct);
        }
        catch (SqlException ex)
        {
            throw new UpdateException("UPDATE_DATABASE_ACCESS", $"Veritabanı şema sürümü okunamadı (SQL {ex.Number}).", ex);
        }
    }

    public async Task<string> BackupAsync(string name, CancellationToken ct)
    {
        try
        {
            await using var connection = await OpenAsync(ct);
            var directory = backupDirectory ?? await ScalarAsync(connection, "SELECT CONVERT(nvarchar(4000), SERVERPROPERTY('InstanceDefaultBackupPath'));", ct) as string;
            var file = string.IsNullOrWhiteSpace(directory) ? name : Path.Combine(directory, name);
            await ExecuteAsync(connection, "DECLARE @db sysname = DB_NAME(); BACKUP DATABASE @db TO DISK = @file WITH COPY_ONLY, CHECKSUM, INIT, FORMAT;", ct, new SqlParameter("@file", file));
            try
            {
                await ExecuteAsync(connection, "RESTORE VERIFYONLY FROM DISK = @file WITH CHECKSUM;", ct, new SqlParameter("@file", file));
            }
            catch (SqlException ex) when (ex.Number is 262 or 3110)
            {
                log("Yedek, sağlama toplamıyla alındı; hesabın RESTORE VERIFYONLY yetkisi olmadığından ayrıca okunmadı.");
            }

            return file;
        }
        catch (SqlException ex)
        {
            throw new UpdateException("UPDATE_DATABASE_BACKUP", $"Veritabanı yedeği alınamadı (SQL {ex.Number}). Veritabanında değişiklik yapılmadı.", ex);
        }
    }

    public async Task ApplyAsync(string script, CancellationToken ct)
    {
        var batches = BatchSeparator().Split(script).Where(b => !string.IsNullOrWhiteSpace(b)).ToArray();
        var current = 0;
        try
        {
            await using var connection = await OpenAsync(ct);
            foreach (var batch in batches)
            {
                current++;
                await ExecuteAsync(connection, batch, ct);
            }
        }
        catch (SqlException ex)
        {
            throw new UpdateException("UPDATE_DATABASE_FAILED", $"Veritabanı güncellenemedi (SQL {ex.Number}, bölüm {current}/{batches.Length}).", ex);
        }
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) throw new UpdateException("UPDATE_DATABASE_ACCESS", "Veritabanı bağlantısı sitenin ayarlarında bulunamadı. updater.json içinde databaseConnection tanımlayın.");
        string value;
        try
        {
            value = new SqlConnectionStringBuilder(connectionString) { ApplicationName = "GIB Framework Updater", Pooling = false }.ConnectionString;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException)
        {
            throw new UpdateException("UPDATE_DATABASE_ACCESS", "Veritabanı bağlantı tanımı geçersiz.", ex);
        }

        var connection = new SqlConnection(value);
        try
        {
            await connection.OpenAsync(ct);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql, CancellationToken ct, params SqlParameter[] parameters)
    {
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = LongCommandSeconds };
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<object?> ScalarAsync(SqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 30 };
        return await command.ExecuteScalarAsync(ct);
    }

    [GeneratedRegex(@"^[ \t]*GO[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex BatchSeparator();
}
