namespace GIBFramework.Services.Signing;

public static class SigningScope
{
    private static readonly AsyncLocal<SigningKeyReference?> Ambient = new();

    public static SigningKeyReference? Current => Ambient.Value;

    public static IDisposable? Use(SigningKeyReference? key)
    {
        if (key is null) return null;
        var previous = Ambient.Value;
        Ambient.Value = key;
        return new Restore(previous);
    }

    private sealed class Restore(SigningKeyReference? previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = previous;
    }
}
