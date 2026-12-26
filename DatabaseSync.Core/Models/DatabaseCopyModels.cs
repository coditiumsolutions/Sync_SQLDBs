namespace DatabaseSync.Core.Models;

public sealed class DatabaseCopyEndpoint
{
    public string DatabaseHint { get; set; } = string.Empty;

    public string DatabaseName { get; set; } = string.Empty;

    public string Server { get; set; } = string.Empty;

    public string? UserId { get; set; }

    public string? Password { get; set; }

    public bool IntegratedSecurity { get; set; }

    public bool Encrypt { get; set; } = true;

    public bool TrustServerCertificate { get; set; } = true;

    public int ConnectionTimeoutSeconds { get; set; } = 30;
}

public sealed class DatabaseCopyRequest
{
    public DatabaseCopyEndpoint Source { get; set; } = new();

    public DatabaseCopyEndpoint Destination { get; set; } = new();

    public bool ReplaceExistingDestination { get; set; }
}

public sealed class DatabaseEndpointTestResult
{
    public bool Success { get; set; }

    public string Message { get; set; } = string.Empty;

    public bool DatabaseExists { get; set; }

    public string? ServerVersion { get; set; }
}

public sealed class DatabaseCopyResult
{
    public bool Success { get; set; }

    public string Message { get; set; } = string.Empty;

    public List<string> Log { get; set; } = [];
}
