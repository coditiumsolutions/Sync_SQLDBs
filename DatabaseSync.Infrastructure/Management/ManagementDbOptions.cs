namespace DatabaseSync.Infrastructure.Management;

public sealed class ManagementDbOptions
{
    public const string SectionName = "ManagementDb";

    /// <summary>
    /// Absolute or content-root-relative path to the SQLite file.
    /// Default <c>Data/management.db</c> ships with publish. Absolute path overrides (Start-SyncInstance.ps1).
    /// Relative paths resolve next to sync-config.json.
    /// </summary>
    public string FilePath { get; set; } = "Data/management.db";
}
