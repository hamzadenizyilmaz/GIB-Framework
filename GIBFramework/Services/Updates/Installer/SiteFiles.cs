namespace GIBFramework.Services.Updates.Installer;

public sealed record ReplacementPlan(IReadOnlyList<string> Replaced, IReadOnlyList<string> Added, IReadOnlyList<string> Removed);

public sealed record InstalledInventory(string Version, string Commit, Guid JobId, IReadOnlyList<string> Files);

public sealed class SiteFiles(string siteRoot, IEnumerable<string> preserve)
{
    private static readonly string[] KeptFiles = ["appsettings.json", "web.config", AppOfflineControl.FileName];
    private static readonly string[] KeptDirectories = ["App_Data", "keys", "evidence", "logs", "efatura-directory", "DAL/Gib", "tools/chrome", ".well-known"];
    private readonly string[] _preserve = [.. preserve.Select(p => p.Replace('\\', '/').Trim('/')).Where(p => p.Length > 0)];

    public bool IsPreserved(string file) =>
        KeptFiles.Contains(file, StringComparer.OrdinalIgnoreCase)
        || (file.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase) && file.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !file.Contains('/'))
        || KeptDirectories.Concat(_preserve).Any(d => file.Equals(d, StringComparison.OrdinalIgnoreCase) || file.StartsWith(d + "/", StringComparison.OrdinalIgnoreCase));

    public ReplacementPlan Plan(IReadOnlyCollection<string> newFiles, InstalledInventory? inventory)
    {
        var files = newFiles.Where(f => !IsPreserved(f) || (KeptFiles.Contains(f, StringComparer.OrdinalIgnoreCase) && !File.Exists(At(siteRoot, f)))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existing = files.Where(f => File.Exists(At(siteRoot, f))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var old = (inventory?.Files ?? ProgramFiles()).Where(f => !IsPreserved(f) && !files.Contains(f) && File.Exists(At(siteRoot, f)));
        return new ReplacementPlan([.. existing.Order(StringComparer.Ordinal)], [.. files.Except(existing, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal)], [.. old.Order(StringComparer.Ordinal)]);
    }

    private IEnumerable<string> ProgramFiles()
    {
        string[] patterns = ["*.dll", "*.exe", "*.pdb", "GIBFramework*.json"];
        var root = patterns.SelectMany(p => Directory.EnumerateFiles(siteRoot, p));
        var satellites = Directory.EnumerateDirectories(siteRoot).SelectMany(d => Directory.EnumerateFiles(d, "*.resources.dll"));
        var panel = At(siteRoot, "wwwroot/app");
        return root.Concat(satellites).Concat(Directory.Exists(panel) ? Directory.EnumerateFiles(panel, "*", SearchOption.AllDirectories) : []).Select(f => Relative(siteRoot, f));
    }

    public void Apply(ReplacementPlan plan, string source, string backup)
    {
        ArgumentNullException.ThrowIfNull(plan);
        foreach (var file in plan.Replaced.Concat(plan.Removed)) Move(At(siteRoot, file), At(backup, file));
        foreach (var file in plan.Replaced.Concat(plan.Added))
        {
            var target = At(siteRoot, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(At(source, file), target, overwrite: true);
        }
    }

    public void Restore(ReplacementPlan plan, string backup)
    {
        ArgumentNullException.ThrowIfNull(plan);
        foreach (var file in plan.Added) File.Delete(At(siteRoot, file));
        foreach (var file in plan.Replaced.Concat(plan.Removed).Where(f => File.Exists(At(backup, f)))) Move(At(backup, file), At(siteRoot, file));
        if (plan.Replaced.Concat(plan.Removed).FirstOrDefault(f => !File.Exists(At(siteRoot, f))) is { } missing)
            throw new UpdateException("UPDATE_RESTORE_INCOMPLETE", $"Önceki sürümün dosyası geri yüklenemedi: {missing}");
    }

    public static IReadOnlyList<string> List(string directory) => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Select(f => Relative(directory, f))];

    private static void Move(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to, overwrite: true);
    }

    private static string Relative(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

    private static string At(string root, string file)
    {
        var path = Path.GetFullPath(file, root);
        return PackageArchive.IsInside(path, root) ? path : throw new UpdateException("UPDATE_PACKAGE_PATH", $"Yol dizin dışına çıkıyor: {file}");
    }
}
