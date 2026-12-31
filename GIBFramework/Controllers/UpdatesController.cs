using System.ComponentModel.DataAnnotations;
using GIBFramework.Infrastructure.Background;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Auth;
using GIBFramework.Services.Updates;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace GIBFramework.Controllers;

public sealed record StageUpdateRequest([Range(1, long.MaxValue)] long ReleaseId);

public sealed record ApplyUpdateRequest([Range(1, long.MaxValue)] long ReleaseId, bool InWindow, [Required, StringLength(200)] string Password, [StringLength(20)] string? TotpCode);

public sealed record RollbackUpdateRequest([Required, StringLength(200)] string Password, [StringLength(20)] string? TotpCode);

[ApiController]
[Route("v3/api/system/updates")]
[Authorize(Policy = Policies.SystemRead)]
[AllowDuringMaintenance]
public sealed class UpdatesController(UpdateService updates, UpdateEnvironment environment, MaintenanceGate gate, AuthService auth, ITenantContext context, IAuditTrail audit) : ControllerBase
{
    public const string RateLimitPolicy = "system-updates";

    [HttpGet]
    public IActionResult Get()
    {
        Response.Headers.CacheControl = "no-store";
        var state = updates.State;
        var availability = updates.Availability;
        SemanticVersion.TryParseTag(state.Candidate?.Tag, out var candidate);
        var summary = new
        {
            installedVersion = environment.InstalledVersion.Core,
            availability,
            candidateVersion = availability is UpdateAvailability.Available or UpdateAvailability.NoPackage ? candidate.Core : null,
            lastSuccessAt = state.LastSuccessAt,
            checkFailed = state.ErrorCode is not null,
            maintenance = gate.IsClosed,
        };
        if (!User.IsInRole(Roles.PlatformSuperAdmin)) return Ok(summary);

        var staged = updates.FindStaged(state.Candidate?.Tag);
        var job = updates.Jobs.FirstOrDefault();
        var helper = updates.Helper;
        return Ok(new
        {
            summary.installedVersion, installedBuild = environment.InstalledVersion.ToString(), summary.availability, summary.candidateVersion, summary.lastSuccessAt, summary.checkFailed, summary.maintenance,
            enabled = environment.Workspace is not null,
            problem = environment.Problem,
            policy = updates.Policy,
            checking = updates.IsChecking,
            lastAttemptAt = state.LastAttemptAt,
            retryAt = state.RetryAt,
            error = state.ErrorCode is null ? null : new { code = state.ErrorCode, message = state.ErrorMessage },
            candidate = state.Candidate is not { } release ? null : new
            {
                releaseId = release.Id, version = candidate?.Core ?? release.Tag, release.Tag, release.Prerelease, release.Name, release.Notes, release.PublishedAt,
                packageProblem = updates.PackageProblem(release),
            },
            staged,
            stage = updates.Stage,
            trustConfigured = environment.Trust.HasKeys,
            helper = new { available = helper?.CanInstall == true, version = helper?.Version, problem = helper is null ? "Kurulum yardımcısından haber alınamıyor." : helper.Problem, databaseProblem = helper?.DatabaseProblem },
            nextWindow = Window(),
            previousVersion = updates.ReturnableVersion,
            job = job.Request is null ? null : JobView(job.Request, job.Status),
        });
    }

    [HttpPost("check")]
    [Authorize(Policy = Policies.PlatformAdmin, AuthenticationSchemes = "Bearer")]
    [EnableRateLimiting(RateLimitPolicy)]
    public IActionResult Check()
    {
        _ = updates.CheckAsync();
        return Accepted("/v3/api/system/updates", new { checking = updates.IsChecking, updates.State.RetryAt });
    }

    [HttpPut("settings")]
    [HttpPost("settings/update")]
    [Authorize(Policy = Policies.PlatformAdmin, AuthenticationSchemes = "Bearer")]
    [EnableRateLimiting(RateLimitPolicy)]
    public async Task<UpdatePolicy> SaveSettings([FromBody] UpdatePolicy request, CancellationToken ct)
    {
        var saved = updates.SavePolicy(request);
        await audit.AppendActorAsync(Guid.Empty, new AuditEntry("SYSTEM_UPDATE_SETTINGS_UPDATED", "SystemUpdate", "settings", Data: saved), ct);
        return saved;
    }

    [HttpPost("stage")]
    [Authorize(Policy = Policies.PlatformAdmin, AuthenticationSchemes = "Bearer")]
    [EnableRateLimiting(RateLimitPolicy)]
    public async Task<IActionResult> Stage([FromBody] StageUpdateRequest request, CancellationToken ct)
    {
        RequireOpen();
        var operation = await updates.StartStageAsync(request.ReleaseId, ct);
        await audit.AppendActorAsync(Guid.Empty, new AuditEntry("SYSTEM_UPDATE_DOWNLOAD_REQUESTED", "SystemUpdate", operation.Version, Data: new { operation.Id, request.ReleaseId }), ct);
        return AcceptedJob(operation.Id);
    }

    [HttpPost("apply")]
    [Authorize(Policy = Policies.PlatformAdmin, AuthenticationSchemes = "Bearer")]
    [EnableRateLimiting(AuthController.LoginRateLimitPolicy)]
    public async Task<IActionResult> Apply([FromBody] ApplyUpdateRequest request, CancellationToken ct)
    {
        await auth.ReauthenticateAsync(request.Password, request.TotpCode, ct);
        var job = await updates.InstallAsync(request.ReleaseId, request.InWindow, context.RequireUser(), ct);
        await audit.AppendActorAsync(Guid.Empty, new AuditEntry("SYSTEM_UPDATE_QUEUED", "SystemUpdate", job.Version, Data: new { job.Id, job.FromVersion, job.NotBefore, job.NotAfter }), ct);
        return AcceptedJob(job.Id);
    }

    [HttpPost("rollback")]
    [Authorize(Policy = Policies.PlatformAdmin, AuthenticationSchemes = "Bearer")]
    [EnableRateLimiting(AuthController.LoginRateLimitPolicy)]
    public async Task<IActionResult> Rollback([FromBody] RollbackUpdateRequest request, CancellationToken ct)
    {
        await auth.ReauthenticateAsync(request.Password, request.TotpCode, ct);
        var job = await updates.RollBackAsync(context.RequireUser(), ct);
        await audit.AppendActorAsync(Guid.Empty, new AuditEntry("SYSTEM_UPDATE_ROLLBACK_QUEUED", "SystemUpdate", job.Version, Data: new { job.Id, job.FromVersion }), ct);
        return AcceptedJob(job.Id);
    }

    [HttpGet("jobs/{id:guid}")]
    [Authorize(Policy = Policies.PlatformAdmin, AuthenticationSchemes = "Bearer")]
    public IActionResult Job(Guid id)
    {
        Response.Headers.CacheControl = "no-store";
        if (updates.Stage is { } stage && stage.Id == id)
            return Ok(new { stage.Id, kind = "Stage", stage.Version, phase = stage.Phase.ToString(), stage.Progress, stage.ErrorCode, stage.Message, finished = stage.IsFinished, stage.StartedAt, stage.UpdatedAt });
        var job = updates.Jobs.FirstOrDefault(j => j.Request.Id == id);
        return job.Request is null ? throw new NotFoundException("Güncelleme işlemi bulunamadı.") : Ok(JobView(job.Request, job.Status));
    }

    private static object JobView(UpdateJobRequest request, UpdateJobStatus? status) => new
    {
        request.Id, kind = request.Kind.ToString(), request.Version, request.FromVersion, request.Automatic, request.RequestedBy, request.RequestedAt, request.NotBefore, request.NotAfter,
        phase = (status?.Phase ?? UpdatePhase.Queued).ToString(), progress = status?.Progress ?? 0, status?.ErrorCode, status?.Message, finished = status?.IsFinished == true,
        rolledBack = status?.Phase == UpdatePhase.RolledBack, history = status?.History ?? [], updatedAt = status?.UpdatedAt ?? request.RequestedAt,
    };

    private object? Window()
    {
        var (start, end) = updates.NextWindow();
        return new { start, end };
    }

    private void RequireOpen()
    {
        if (gate.IsClosed) throw new ConflictException("UPDATE_IN_PROGRESS", "Bir kurulum sürüyor.");
    }

    private AcceptedResult AcceptedJob(Guid id) => Accepted($"/v3/api/system/updates/jobs/{id:D}", new { jobId = id });
}
