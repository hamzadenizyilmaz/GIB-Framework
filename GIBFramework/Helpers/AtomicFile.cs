using System.Text.Json;

namespace GIBFramework.Helpers;

internal static class AtomicFile
{
    public static void WriteJson<T>(string destination, T value, JsonSerializerOptions? options = null) =>
        WriteText(destination, JsonSerializer.Serialize(value, options));

    public static void WriteText(string destination, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        var directory = Path.GetDirectoryName(Path.GetFullPath(destination));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var staging = $"{destination}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(staging, content);
            File.Move(staging, destination, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(staging))
                {
                    File.Delete(staging);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
