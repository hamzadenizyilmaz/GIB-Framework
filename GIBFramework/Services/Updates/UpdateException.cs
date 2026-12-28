namespace GIBFramework.Services.Updates;

public sealed class UpdateException(string code, string message, Exception? inner = null) : Exception(message, inner)
{
    public string Code { get; } = code;
}
