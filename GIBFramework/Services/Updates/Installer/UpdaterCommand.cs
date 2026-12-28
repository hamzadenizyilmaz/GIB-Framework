using System.Text;

namespace GIBFramework.Services.Updates.Installer;

public static class UpdaterCommand
{
    public const string Name = "updater";

    public static async Task<int> RunAsync(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var command = args.FirstOrDefault() ?? "help";
        if (command is not ("run-once" or "watch" or "check"))
        {
            Console.WriteLine("""
                GIB Framework kurulum yardımcısı: GIBFramework.exe updater <komut>
                  run-once   Bekleyen ilk kurulumu yürütür, yarım kalan kurulumu kurtarır ve çıkar.
                  watch      Durdurulana kadar on saniyede bir run-once çalıştırır.
                  check      Ayarı, anahtarları, yazma yetkisini ve sağlık adresini denetler.
                  --config   Ayar dosyası; verilmezse uygulamanın yanındaki updater.json.
                """);
            return command == "help" ? 0 : 2;
        }

        var configIndex = Array.IndexOf(args, "--config");
        var configPath = configIndex >= 0 && configIndex + 1 < args.Length ? args[configIndex + 1] : Path.Combine(AppContext.BaseDirectory, "updater.json");
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            return await RunAsync(command, UpdaterConfig.Load(configPath), stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return 0;
        }
        catch (UpdateException ex)
        {
            Console.Error.WriteLine($"{ex.Code}: {ex.Message}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }

    private static async Task<int> RunAsync(string command, UpdaterConfig config, CancellationToken ct)
    {
        var logs = Path.Combine(config.WorkRoot, "logs");
        void Log(string text)
        {
            var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} {text}";
            Console.WriteLine(line);
            Directory.CreateDirectory(logs);
            File.AppendAllText(Path.Combine(logs, $"updater-{DateTime.UtcNow:yyyyMM}.log"), line + Environment.NewLine);
        }

        using var probe = new HttpHealthProbe(config);
        var control = new AppOfflineControl(config.SiteRoot, TimeSpan.FromSeconds(config.StopTimeoutSeconds));
        var database = new SqlDatabaseUpgrade(SqlDatabaseUpgrade.ResolveConnection(config), config.DatabaseBackupDirectory, Log);
        var engine = new UpdateEngine(config, control, probe, database, UpdateTrust.Load(config.TrustedKeys), TimeProvider.System, Log);
        if (command == "check")
        {
            Directory.CreateDirectory(config.WorkRoot);
            var (problem, databaseProblem) = await engine.BeatAsync(ct);
            var unhealthy = await probe.CheckAsync(ct);
            Console.WriteLine($"Kurulu sürüm: {InstalledVersion.Read(config.SiteRoot)}");
            Console.WriteLine($"Kurulum yetkisi: {problem ?? "tamam"}");
            Console.WriteLine($"Veritabanı yetkisi: {databaseProblem ?? "tamam"}");
            Console.WriteLine($"Sağlık denetimi: {unhealthy ?? "tamam"}");
            return problem is null && databaseProblem is null && unhealthy is null ? 0 : 1;
        }

        do
        {
            while (await engine.RunOnceAsync(ct))
            {
            }

            if (command == "watch") await Task.Delay(TimeSpan.FromSeconds(10), ct);
        }
        while (command == "watch");
        return 0;
    }
}
