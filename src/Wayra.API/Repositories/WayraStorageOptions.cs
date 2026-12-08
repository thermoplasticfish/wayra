namespace Wayra.API.Repositories;

public sealed class WayraStorageOptions
{
    public const string SectionName = "Storage";

    public const string DefaultDevEmail = "dev@wayra.com";
    public const string DefaultDevPassword = "12345678";

    /// <summary>
    /// Directory where plaintext JSON account and per-account trip files are stored.
    /// Relative paths resolve against the API content root.
    /// </summary>
    public string DataDirectory { get; init; } = Path.Combine(".local", "wayra-data");

    /// <summary>
    /// Whether to ensure the default development account (dev@wayra.com) exists on startup.
    /// </summary>
    public bool SeedDefaultAccount { get; init; } = true;

    public static string ResolveDataDirectory(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = configuration[$"{SectionName}:{nameof(DataDirectory)}"];
        var rawPath = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(".local", "wayra-data")
            : configured.Trim();

        return Path.IsPathRooted(rawPath)
            ? Path.GetFullPath(rawPath)
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, rawPath));
    }
}
