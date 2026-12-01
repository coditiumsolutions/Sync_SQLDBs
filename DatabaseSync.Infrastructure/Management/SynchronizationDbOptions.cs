namespace DatabaseSync.Infrastructure.Management;

public sealed class SynchronizationDbOptions
{
    public const string SectionName = "SynchronizationDb";

    /// <summary>
    /// SQLite file for Synchronization projects.
    /// Default <c>Data/synchronization.db</c> ships with publish. Absolute path overrides (Start-SyncInstance.ps1).
    /// </summary>
    public string FilePath { get; set; } = "Data/synchronization.db";
}
