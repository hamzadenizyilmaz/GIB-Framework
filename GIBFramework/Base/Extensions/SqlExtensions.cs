using System.Data;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Base.Extensions;

public static class SqlExtensions
{
    private static int defaultCommandTimeoutSeconds = 30;

    internal static int DefaultCommandTimeoutSeconds
    {
        get => Volatile.Read(ref defaultCommandTimeoutSeconds);
        set => Volatile.Write(ref defaultCommandTimeoutSeconds, Math.Clamp(value, 1, 3600));
    }

    public static string? LikePattern(string? text) => string.IsNullOrWhiteSpace(text)
        ? null
        : "%" + text.Trim().Replace("[", "[[]", StringComparison.Ordinal).Replace("%", "[%]", StringComparison.Ordinal).Replace("_", "[_]", StringComparison.Ordinal) + "%";

    public static SqlCommand Command(this SqlConnection connection, string sql, SqlTransaction? transaction = null, int? commandTimeoutSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new SqlCommand(sql, connection, transaction)
        {
            CommandTimeout = commandTimeoutSeconds ?? DefaultCommandTimeoutSeconds,
        };
    }

    public static SqlCommand With(this SqlCommand command, string name, object? value)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    public static SqlCommand WithDecimal(this SqlCommand command, string name, decimal value)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Parameters.Add(new SqlParameter(name, SqlDbType.Decimal) { Precision = 19, Scale = 4, Value = value });
        return command;
    }

    public static SqlCommand WithMax(this SqlCommand command, string name, string? value)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Parameters.Add(new SqlParameter(name, SqlDbType.NVarChar, -1) { Value = (object?)value ?? DBNull.Value });
        return command;
    }

    public static string? GetNullableString(this SqlDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var i = reader.GetOrdinal(column);
        return reader.IsDBNull(i) ? null : reader.GetString(i);
    }

    public static string? GetNullableString(this SqlDataReader reader, int ordinal)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    public static Guid? GetNullableGuid(this SqlDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var i = reader.GetOrdinal(column);
        return reader.IsDBNull(i) ? null : reader.GetGuid(i);
    }

    public static Guid? GetNullableGuid(this SqlDataReader reader, int ordinal)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.IsDBNull(ordinal) ? null : reader.GetGuid(ordinal);
    }

    public static DateTimeOffset? GetNullableDateTimeOffset(this SqlDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var i = reader.GetOrdinal(column);
        return reader.IsDBNull(i) ? null : reader.GetDateTimeOffset(i);
    }

    public static DateOnly? GetNullableDateOnly(this SqlDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var i = reader.GetOrdinal(column);
        return reader.IsDBNull(i) ? null : DateOnly.FromDateTime(reader.GetDateTime(i));
    }

    public static T Get<T>(this SqlDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.GetFieldValue<T>(reader.GetOrdinal(column));
    }

    public static T Get<T>(this SqlDataReader reader, int ordinal)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.GetFieldValue<T>(ordinal);
    }
}
