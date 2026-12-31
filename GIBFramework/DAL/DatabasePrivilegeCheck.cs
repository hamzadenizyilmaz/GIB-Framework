using Microsoft.Data.SqlClient;

namespace GIBFramework.DAL;

public sealed partial class DatabasePrivilegeCheck(DatabaseOptions options, ILogger<DatabasePrivilegeCheck> logger)
{
    public bool Excessive { get; private set; }

    public async Task RunAsync(CancellationToken ct)
    {
        await using var connection = new SqlConnection(options.ConnectionString);
        await connection.OpenAsync(ct);
        Excessive = await IsExcessiveAsync(connection, ct);
        if (Excessive)
        {
            Log.Excessive(logger);
        }
    }

    internal static async Task<bool> IsExcessiveAsync(SqlConnection connection, CancellationToken ct)
    {
        await using var command = new SqlCommand("""
            SELECT CASE WHEN HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'ALTER ANY SECURITY POLICY') = 1
                          OR HAS_PERMS_BY_NAME(N'dbo.AuditEvents', 'OBJECT', 'ALTER') = 1 THEN 1 ELSE 0 END;
            """, connection);
        return await command.ExecuteScalarAsync(ct) is 1;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Uygulamanın SQL hesabı satır güvenliğini ve denetim tetikleyicilerini kapatabilecek yetkiye sahip. database/GIBFramework-AppRole.sql betiğindeki sınırlı rolü kullanın.")]
        public static partial void Excessive(ILogger logger);
    }
}
