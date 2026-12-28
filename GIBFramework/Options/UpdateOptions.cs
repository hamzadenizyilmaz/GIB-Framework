using GIBFramework.Services.Updates;

namespace GIBFramework.Options;

public sealed class UpdateOptions
{
    public const string Section = "Updates";

    public bool Enabled { get; set; } = true;

    public string WorkRoot { get; set; } = string.Empty;

    public TrustedUpdateKey[] TrustedKeys { get; set; } = [];

    public string DevelopmentSourceUrl { get; set; } = string.Empty;
}
