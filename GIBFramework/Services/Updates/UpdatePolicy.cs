using System.Globalization;

namespace GIBFramework.Services.Updates;

public enum UpdateMode
{
    Off,
    Notify,
    Approval,
    Automatic,
}

public enum UpdateChannel
{
    Stable,
    Prerelease,
}

public sealed record UpdatePolicy(UpdateMode Mode, UpdateChannel Channel, int CheckIntervalHours, string WindowStart, int WindowMinutes, IReadOnlyList<DayOfWeek> WindowDays)
{
    public static UpdatePolicy Default { get; } = new(UpdateMode.Approval, UpdateChannel.Stable, 12, "02:00", 120, [.. Enum.GetValues<DayOfWeek>()]);

    public UpdatePolicy Validate()
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(Mode) || !Enum.IsDefined(Channel)) errors.Add("Kurulum biçimi veya kanal geçersiz.");
        if (CheckIntervalHours is < 1 or > 168) errors.Add("Denetim aralığı 1 ile 168 saat arasında olmalıdır.");
        if (!TimeOnly.TryParseExact(WindowStart, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) errors.Add("Bakım başlangıcı SS:DD biçiminde olmalıdır.");
        if (WindowMinutes is < 30 or > 720) errors.Add("Bakım süresi 30 ile 720 dakika arasında olmalıdır.");
        if (WindowDays is not { Count: > 0 } || WindowDays.Any(d => !Enum.IsDefined(d))) errors.Add("En az bir bakım günü seçin.");
        return errors.Count == 0 ? this with { WindowDays = [.. WindowDays.Distinct().Order()] } : throw new ValidationFailedException("UPDATE_POLICY_INVALID", "Güncelleme ayarları geçersiz.", errors);
    }

    public (DateTimeOffset Start, DateTimeOffset End) NextWindow(DateTimeOffset now)
    {
        var start = TimeOnly.ParseExact(WindowStart, "HH:mm", CultureInfo.InvariantCulture);
        var today = TurkeyTime.ToTurkey(now);
        for (var offset = -1; offset <= 7; offset++)
        {
            var day = today.Date.AddDays(offset);
            if (!WindowDays.Contains(day.DayOfWeek)) continue;
            var opens = new DateTimeOffset(day + start.ToTimeSpan(), today.Offset);
            var closes = opens.AddMinutes(WindowMinutes);
            if (closes - now > TimeSpan.FromMinutes(15)) return (opens.ToUniversalTime(), closes.ToUniversalTime());
        }

        throw new InvalidOperationException("Bakım penceresi hesaplanamadı.");
    }
}

public sealed class UpdatePolicyStore(IHostEnvironment host)
{
    private readonly string _path = Path.Combine(host.ContentRootPath, "App_Data", "updates.json");

    public UpdatePolicy Get() => UpdateWorkspace.Read<UpdatePolicy>(_path) ?? UpdatePolicy.Default;

    public UpdatePolicy Save(UpdatePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var valid = policy.Validate();
        UpdateWorkspace.Write(_path, valid);
        return valid;
    }
}
