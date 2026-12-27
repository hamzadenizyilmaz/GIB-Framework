using System.Security.Cryptography;
using GIBFramework.Base.Extensions;
using Microsoft.AspNetCore.DataProtection;

namespace GIBFramework.DAL.GibPortal;

public sealed record StoredPortalCredential(
    Guid TenantId,
    string Channel,
    GibPortalEnvironment Environment,
    string UserCode,
    string Password,
    string? Token,
    string? PortalTaxId,
    string? PortalTitle,
    string ConnectedBy,
    string? ConnectedByName,
    DateTimeOffset ConnectedAt,
    DateTimeOffset UpdatedAt);

public sealed record StoredPortalCredentialSave(
    Guid TenantId,
    string Channel,
    GibPortalEnvironment Environment,
    string UserCode,
    string Password,
    string? Token,
    string? PortalTaxId,
    string? PortalTitle,
    string ConnectedBy,
    string? ConnectedByName,
    DateTimeOffset ConnectedAt);

/// <summary>
/// Firma başına en fazla 1 e-Arşiv ve 1 e-Fatura portal giriş bilgisini şifreli olarak veritabanında saklar.
/// Yeni bir giriş yapıldığında aynı firma + kanal için eski kayıt silinip yenisi yazılır.
/// </summary>
public sealed class GibPortalCredentialRepository(
    SqlConnectionFactory connections,
    IDataProtectionProvider dataProtection,
    ILogger<GibPortalCredentialRepository> logger)
{
    public const string ChannelEArsiv = "EArsiv";
    public const string ChannelEFatura = "EFatura";

    private readonly IDataProtector _protector = dataProtection.CreateProtector("GIBFramework.GibPortal.Credentials.v1");

    public async Task<StoredPortalCredential?> GetAsync(Guid tenantId, string channel, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SELECT TenantId, Channel, Environment, UserCode, PasswordProtected, TokenProtected,
                   PortalTaxId, PortalTitle, ConnectedBy, ConnectedByName, ConnectedAt, UpdatedAt
            FROM dbo.GibPortalCredentials
            WHERE TenantId = @t AND Channel = @ch;
            """).With("@t", tenantId).With("@ch", channel);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        var envRaw = reader.GetString(2);
        var env = Enum.TryParse<GibPortalEnvironment>(envRaw, ignoreCase: true, out var parsed)
            ? parsed
            : GibPortalEnvironment.Test;

        var passwordProtected = reader.GetString(4);
        var tokenProtected = reader.IsDBNull(5) ? null : reader.GetString(5);

        string password;
        string? token = null;
        try
        {
            password = _protector.Unprotect(passwordProtected);
            if (!string.IsNullOrEmpty(tokenProtected))
            {
                token = _protector.Unprotect(tokenProtected);
            }
        }
        catch (CryptographicException ex)
        {
            logger.LogWarning(ex, "Kayıtlı GİB {Channel} portal parolası çözülemedi (anahtar değişmiş olabilir); kayıt temizleniyor.", channel);
            return null;
        }

        return new StoredPortalCredential(
            TenantId: reader.GetGuid(0),
            Channel: reader.GetString(1),
            Environment: env,
            UserCode: reader.GetString(3),
            Password: password,
            Token: token,
            PortalTaxId: reader.IsDBNull(6) ? null : reader.GetString(6),
            PortalTitle: reader.IsDBNull(7) ? null : reader.GetString(7),
            ConnectedBy: reader.GetString(8),
            ConnectedByName: reader.IsDBNull(9) ? null : reader.GetString(9),
            ConnectedAt: reader.GetDateTimeOffset(10),
            UpdatedAt: reader.GetDateTimeOffset(11));
    }

    public async Task ReplaceAsync(StoredPortalCredentialSave save, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(save);
        var passwordProtected = _protector.Protect(save.Password);
        var tokenProtected = string.IsNullOrEmpty(save.Token) ? null : _protector.Protect(save.Token);

        await using var conn = await connections.OpenForTenantAsync(save.TenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);

        // Eski kayıt silinir, yerine yeni hesap kaydedilir (firma + kanal başına en fazla 1 kayıt).
        await using (var del = scope.Connection.Command(
            "DELETE FROM dbo.GibPortalCredentials WHERE TenantId = @t AND Channel = @ch;",
            scope.Transaction).With("@t", save.TenantId).With("@ch", save.Channel))
        {
            await del.ExecuteNonQueryAsync(ct);
        }

        await using (var ins = scope.Connection.Command("""
            INSERT INTO dbo.GibPortalCredentials (
                TenantId, Channel, Environment, UserCode, PasswordProtected, TokenProtected,
                PortalTaxId, PortalTitle, ConnectedBy, ConnectedByName, ConnectedAt, UpdatedAt)
            VALUES (
                @t, @ch, @env, @user, @pass, @tok,
                @tax, @title, @by, @byName, @at, @at);
            """, scope.Transaction)
            .With("@t", save.TenantId)
            .With("@ch", save.Channel)
            .With("@env", save.Environment.ToString())
            .With("@user", save.UserCode.Trim())
            .With("@pass", passwordProtected)
            .With("@tok", tokenProtected)
            .With("@tax", string.IsNullOrWhiteSpace(save.PortalTaxId) ? null : save.PortalTaxId.Trim())
            .With("@title", string.IsNullOrWhiteSpace(save.PortalTitle) ? null : save.PortalTitle.Trim())
            .With("@by", save.ConnectedBy)
            .With("@byName", string.IsNullOrWhiteSpace(save.ConnectedByName) ? null : save.ConnectedByName.Trim())
            .With("@at", save.ConnectedAt))
        {
            await ins.ExecuteNonQueryAsync(ct);
        }

        await scope.Transaction.CommitAsync(ct);
    }

    public async Task UpdateTokenAsync(Guid tenantId, string channel, string token, DateTimeOffset updatedAt, CancellationToken ct)
    {
        var tokenProtected = _protector.Protect(token);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            UPDATE dbo.GibPortalCredentials
            SET TokenProtected = @tok, UpdatedAt = @now
            WHERE TenantId = @t AND Channel = @ch;
            """).With("@t", tenantId).With("@ch", channel).With("@tok", tokenProtected).With("@now", updatedAt);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteAsync(Guid tenantId, string channel, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command(
            "DELETE FROM dbo.GibPortalCredentials WHERE TenantId = @t AND Channel = @ch;")
            .With("@t", tenantId)
            .With("@ch", channel);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
