using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GIBFramework.Middleware;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Backup;

namespace GIBFramework.Controllers;

[ApiController]
[Route("v3/api/backups")]
[Authorize(Policy = Policies.BackupManage, Roles = Roles.PlatformSuperAdmin)]
public sealed class BackupController(BackupService backups, IAuditTrail audit, ITenantContext context) : ControllerBase
{
    [HttpGet("providers")]
    public IActionResult Providers() => Ok(BackupProviderCatalog.All);

    [HttpGet("configs")]
    public async Task<IActionResult> ListConfigs(CancellationToken ct) => Ok(await backups.ListConfigsAsync(ct));

    [HttpPost("configs")]
    [RequireRecentAuth]
    public async Task<IActionResult> CreateConfig([FromBody] SaveBackupConfigRequest request, CancellationToken ct)
    {
        var saved = await backups.SaveConfigAsync(null, request, context.RequireUser(), ct);
        await audit.AppendActorAsync(context.TenantId ?? Guid.Empty, new AuditEntry("BACKUP_CONFIG_CREATED", "Backup", saved.Id.ToString(), Data: new { saved.Name, saved.Provider }), ct);
        return Ok(saved);
    }

    [HttpPut("configs/{id:guid}")]
    [HttpPost("configs/{id:guid}/update")]
    [RequireRecentAuth]
    public async Task<IActionResult> UpdateConfig(Guid id, [FromBody] SaveBackupConfigRequest request, CancellationToken ct)
    {
        var saved = await backups.SaveConfigAsync(id, request, context.RequireUser(), ct);
        await audit.AppendActorAsync(context.TenantId ?? Guid.Empty, new AuditEntry("BACKUP_CONFIG_UPDATED", "Backup", id.ToString(), Data: new { saved.Name, saved.Provider }), ct);
        return Ok(saved);
    }

    [HttpDelete("configs/{id:guid}")]
    [HttpPost("configs/{id:guid}/delete")]
    [RequireRecentAuth]
    public async Task<IActionResult> DeleteConfig(Guid id, CancellationToken ct)
    {
        var deleted = await backups.DeleteConfigAsync(id, ct);
        if (deleted) await audit.AppendActorAsync(context.TenantId ?? Guid.Empty, new AuditEntry("BACKUP_CONFIG_DELETED", "Backup", id.ToString()), ct);
        return deleted ? NoContent() : NotFound();
    }

    [HttpPost("configs/{id:guid}/test")]
    public async Task<IActionResult> TestConfig(Guid id, CancellationToken ct)
    {
        await backups.TestConfigAsync(id, ct);
        return Ok(new { ok = true, message = "Bağlantı ve yazma/silme testi başarılı." });
    }

    [HttpGet("runs")]
    public async Task<IActionResult> Runs(CancellationToken ct) => Ok(await backups.ListRunsAsync(ct));

    [HttpPost("runs")]
    [RequireRecentAuth]
    public async Task<IActionResult> RunNow([FromBody] RunBackupRequest request, CancellationToken ct)
    {
        var run = await backups.ExecuteBackupAsync(request, context.RequireUser(), "Manual", ct);
        await audit.AppendActorAsync(context.TenantId ?? Guid.Empty, new AuditEntry("BACKUP_EXECUTED", "Backup", run.Id.ToString(), Data: new { run.FileName, run.Provider, run.SizeBytes }), ct);
        return Ok(run);
    }

    [HttpGet("runs/{id:guid}/download")]
    [RequireRecentAuth]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var (data, fileName) = await backups.DownloadRunAsync(id, ct);
        await audit.AppendActorAsync(context.TenantId ?? Guid.Empty, new AuditEntry("BACKUP_DOWNLOADED", "Backup", id.ToString(), Data: new { fileName }), ct);
        return File(data, "application/octet-stream", fileName);
    }

    [HttpPost("runs/{id:guid}/restore")]
    [RequireRecentAuth]
    public async Task<IActionResult> Restore(Guid id, [FromBody] RestoreBackupRequest request, CancellationToken ct)
    {
        var run = await backups.RestoreFromRunAsync(id, request, context.RequireUser(), ct);
        await audit.AppendActorAsync(context.TenantId ?? Guid.Empty, new AuditEntry("BACKUP_RESTORED", "Backup", id.ToString(), Data: new { run.Scope, run.TableCount, run.RecordCount, request.RestoreSecuritySettings }), ct);
        return Ok(run);
    }

    [HttpPost("restore/upload")]
    [RequireRecentAuth]
    [RequestSizeLimit(512 * 1024 * 1024)]
    public async Task<IActionResult> RestoreUpload(IFormFile file, [FromForm] string? scope, [FromForm] string? encryptionPassphrase, [FromForm] bool restoreAuditEvents, [FromForm] bool confirmMerge, [FromForm] bool restoreSecuritySettings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(file);
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var run = await backups.RestoreBytesAsync(ms.ToArray(), file.FileName,
            new RestoreBackupRequest(scope ?? "Full", encryptionPassphrase, restoreAuditEvents, confirmMerge, restoreSecuritySettings), null, context.RequireUser(), ct);
        await audit.AppendActorAsync(context.TenantId ?? Guid.Empty, new AuditEntry("BACKUP_RESTORED_UPLOAD", "Backup", run.Id.ToString(), Data: new { file.FileName, run.TableCount, run.RecordCount, restoreSecuritySettings }), ct);
        return Ok(run);
    }
}
