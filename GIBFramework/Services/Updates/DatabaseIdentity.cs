using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Services.Updates;

public sealed record DatabaseIdentity(int Schema, string Key)
{
    public static async Task<DatabaseIdentity> ReadAsync(SqlConnection connection, CancellationToken ct)
    {
        await using var command = new SqlCommand("""
            SELECT (SELECT MAX(Version) FROM dbo.SchemaInfo), CONCAT(@@SERVERNAME, N'|', name, N'|', CONVERT(nvarchar(30), create_date, 126))
              FROM sys.databases WHERE database_id = DB_ID();
            """, connection) { CommandTimeout = 30 };
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct) || await reader.IsDBNullAsync(0, ct)) throw new UpdateException("UPDATE_SCHEMA_INCOMPATIBLE", "Veritabanı şema sürümü okunamadı.");
        return new DatabaseIdentity(reader.GetInt32(0), Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(reader.GetString(1)))));
    }
}

public static class DatabaseScript
{
    public const string FileName = "database/GIBFramework-Update.sql";

    public static bool IsApplied(string siteRoot, byte[] script, int schema, int targetSchema)
    {
        var installed = Path.Combine(siteRoot, FileName);
        return schema == targetSchema && File.Exists(installed) && File.ReadAllBytes(installed).AsSpan().SequenceEqual(script);
    }
}
