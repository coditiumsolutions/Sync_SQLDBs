using System.Text.RegularExpressions;
using DatabaseSync.Core.Interfaces;
using DatabaseSync.Core.Models;
using DatabaseSync.Core.Sql;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.SqlServer.Dac;

namespace DatabaseSync.Infrastructure.Services;

public sealed class DatabaseCopyService : IDatabaseCopyService
{
    private static readonly Regex DatabaseNamePattern = new(
        @"^[A-Za-z0-9][A-Za-z0-9_\-]{0,127}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly ILogger<DatabaseCopyService> _logger;

    public DatabaseCopyService(ILogger<DatabaseCopyService> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<DatabaseEndpointTestResult> TestEndpointAsync(
        DatabaseCopyEndpoint endpoint,
        bool connectToMasterIfDatabaseMissing,
        CancellationToken cancellationToken = default)
    {
        var validation = ValidateEndpoint(endpoint, requireDatabase: true);
        if (validation is not null)
        {
            return FailTest(validation);
        }

        try
        {
            await using var connection = new SqlConnection(BuildConnectionString(endpoint, endpoint.DatabaseName));
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            var version = await ReadVersionAsync(connection, cancellationToken).ConfigureAwait(false);
            return new DatabaseEndpointTestResult
            {
                Success = true,
                DatabaseExists = true,
                ServerVersion = version,
                Message = $"Connected to {endpoint.Server} / {endpoint.DatabaseName}."
            };
        }
        catch (Exception ex) when (connectToMasterIfDatabaseMissing && IsMissingDatabase(ex))
        {
            try
            {
                await using var master = new SqlConnection(BuildConnectionString(endpoint, "master"));
                await master.OpenAsync(cancellationToken).ConfigureAwait(false);
                var version = await ReadVersionAsync(master, cancellationToken).ConfigureAwait(false);
                var exists = await DatabaseExistsAsync(master, endpoint.DatabaseName, cancellationToken).ConfigureAwait(false);
                return new DatabaseEndpointTestResult
                {
                    Success = true,
                    DatabaseExists = exists,
                    ServerVersion = version,
                    Message = exists
                        ? $"Connected to {endpoint.Server} / {endpoint.DatabaseName}."
                        : $"Connected to {endpoint.Server}. Database '{endpoint.DatabaseName}' does not exist yet and will be created."
                };
            }
            catch (Exception masterEx)
            {
                return FailTest(Sanitize(masterEx.Message));
            }
        }
        catch (Exception ex)
        {
            return FailTest(Sanitize(ex.Message));
        }
    }

    public async Task<DatabaseCopyResult> CopyAsync(
        DatabaseCopyRequest request,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var log = new List<string>();
        void Report(string message)
        {
            log.Add(message);
            progress?.Report(message);
            _logger.LogInformation("{CopyMessage}", message);
        }

        var sourceError = ValidateEndpoint(request.Source, requireDatabase: true);
        if (sourceError is not null)
        {
            return FailCopy(sourceError, log);
        }

        var destError = ValidateEndpoint(request.Destination, requireDatabase: true);
        if (destError is not null)
        {
            return FailCopy(destError, log);
        }

        if (SameDatabase(request.Source, request.Destination))
        {
            return FailCopy("Source and destination cannot be the same server and database.", log);
        }

        var sourceTest = await TestEndpointAsync(request.Source, connectToMasterIfDatabaseMissing: false, cancellationToken)
            .ConfigureAwait(false);
        if (!sourceTest.Success)
        {
            return FailCopy("Source connection failed: " + sourceTest.Message, log);
        }

        Report($"Source connected: {Describe(request.Source)}");

        var destTest = await TestEndpointAsync(request.Destination, connectToMasterIfDatabaseMissing: true, cancellationToken)
            .ConfigureAwait(false);
        if (!destTest.Success)
        {
            return FailCopy("Destination connection failed: " + destTest.Message, log);
        }

        Report(destTest.Message);

        if (destTest.DatabaseExists && !request.ReplaceExistingDestination)
        {
            return FailCopy(
                $"Destination database '{request.Destination.DatabaseName}' already exists on {request.Destination.Server}. Tick Replace existing destination database to overwrite it.",
                log);
        }

        var workDir = Path.Combine(Path.GetTempPath(), "DatabaseSyncCopy", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);
        var dacpacPath = Path.Combine(workDir, "source.dacpac");

        try
        {
            Report("Exporting source database with schema and data...");
            await Task.Run(() => ExtractDacpac(request.Source, dacpacPath, Report, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            Report("Source export finished.");

            if (destTest.DatabaseExists && request.ReplaceExistingDestination)
            {
                Report($"Dropping existing destination database '{request.Destination.DatabaseName}'...");
                await DropDatabaseAsync(request.Destination, cancellationToken).ConfigureAwait(false);
                Report("Existing destination database dropped.");
            }

            Report($"Importing copy to {Describe(request.Destination)}...");
            await Task.Run(() => DeployDacpac(request.Destination, dacpacPath, Report, cancellationToken), cancellationToken)
                .ConfigureAwait(false);

            var verify = await TestEndpointAsync(request.Destination, connectToMasterIfDatabaseMissing: false, cancellationToken)
                .ConfigureAwait(false);
            if (!verify.Success)
            {
                return FailCopy("Copy finished, but the destination database could not be opened: " + verify.Message, log);
            }

            Report($"Copy complete. Destination {Describe(request.Destination)} is ready.");
            return new DatabaseCopyResult
            {
                Success = true,
                Message = $"Copied {request.Source.DatabaseName} from {request.Source.Server} to {request.Destination.DatabaseName} on {request.Destination.Server}.",
                Log = log
            };
        }
        catch (OperationCanceledException)
        {
            return FailCopy("Database copy was cancelled.", log);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Database copy failed.");
            return FailCopy(Sanitize(DescribeFailure(ex)), log);
        }
        finally
        {
            TryDeleteDirectory(workDir);
        }
    }

    private static void ExtractDacpac(
        DatabaseCopyEndpoint source,
        string dacpacPath,
        Action<string> report,
        CancellationToken cancellationToken)
    {
        var services = CreateDacServices(BuildConnectionString(source, source.DatabaseName), report);
        services.Extract(
            dacpacPath,
            source.DatabaseName,
            source.DatabaseName,
            new Version(1, 0, 0),
            "Database copy extract",
            tables: null,
            CreateExtractOptions(),
            cancellationToken);
    }

    private static void DeployDacpac(
        DatabaseCopyEndpoint destination,
        string dacpacPath,
        Action<string> report,
        CancellationToken cancellationToken)
    {
        var services = CreateDacServices(BuildConnectionString(destination, "master"), report);
        using var package = DacPackage.Load(dacpacPath);
        services.Deploy(
            package,
            destination.DatabaseName,
            upgradeExisting: false,
            CreateDeployOptions(),
            cancellationToken);
    }

    private static DacExtractOptions CreateExtractOptions() => new()
    {
        CommandTimeout = 0,
        DatabaseLockTimeout = -1,
        LongRunningCommandTimeout = 0,
        ExtractAllTableData = true,
        ExtractApplicationScopedObjectsOnly = true,
        ExtractReferencedServerScopedElements = false,
        IgnorePermissions = true,
        IgnoreUserLoginMappings = true,
        VerifyExtraction = false
    };

    private static DacDeployOptions CreateDeployOptions() => new()
    {
        CommandTimeout = 0,
        DatabaseLockTimeout = -1,
        LongRunningCommandTimeout = 0,
        CreateNewDatabase = true,
        BlockOnPossibleDataLoss = false,
        IgnoreLoginSids = true,
        AllowIncompatiblePlatform = true,
        ExcludeObjectTypes =
        [
            ObjectType.Users,
            ObjectType.Logins,
            ObjectType.Permissions,
            ObjectType.RoleMembership,
            ObjectType.Credentials,
            ObjectType.DatabaseScopedCredentials,
            ObjectType.LinkedServerLogins,
            ObjectType.ServerRoleMembership
        ]
    };

    private static DacServices CreateDacServices(string connectionString, Action<string> report)
    {
        var services = new DacServices(connectionString);
        services.Message += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Message?.Message))
            {
                report(e.Message.Message);
            }
        };
        services.ProgressChanged += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Message))
            {
                report($"{e.Status}: {e.Message}");
            }
        };
        return services;
    }

    private static async Task DropDatabaseAsync(DatabaseCopyEndpoint destination, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(BuildConnectionString(destination, "master"));
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var quoted = SqlQuoting.Quote(destination.DatabaseName);
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 0;
        command.CommandText = $"""
            IF DB_ID(@name) IS NOT NULL
            BEGIN
                ALTER DATABASE {quoted} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE {quoted};
            END
            """;
        command.Parameters.AddWithValue("@name", destination.DatabaseName);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> DatabaseExistsAsync(
        SqlConnection master,
        string databaseName,
        CancellationToken cancellationToken)
    {
        await using var command = master.CreateCommand();
        command.CommandText = "SELECT CASE WHEN DB_ID(@name) IS NULL THEN 0 ELSE 1 END;";
        command.Parameters.AddWithValue("@name", databaseName);
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(value) == 1;
    }

    private static async Task<string?> ReadVersionAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT @@VERSION;";
        var raw = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        return raw?
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?
            .Trim();
    }

    private static string BuildConnectionString(DatabaseCopyEndpoint endpoint, string catalog)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = endpoint.Server.Trim(),
            InitialCatalog = catalog,
            ConnectTimeout = Math.Max(endpoint.ConnectionTimeoutSeconds, 5),
            Encrypt = endpoint.Encrypt,
            TrustServerCertificate = endpoint.TrustServerCertificate,
            ApplicationName = "Coditium.DatabaseSync.Copy",
            PersistSecurityInfo = false
        };

        if (endpoint.IntegratedSecurity)
        {
            builder.IntegratedSecurity = true;
        }
        else
        {
            builder.IntegratedSecurity = false;
            builder.UserID = endpoint.UserId ?? string.Empty;
            builder.Password = endpoint.Password ?? string.Empty;
        }

        return builder.ConnectionString;
    }

    private static string? ValidateEndpoint(DatabaseCopyEndpoint endpoint, bool requireDatabase)
    {
        if (string.IsNullOrWhiteSpace(endpoint.Server))
        {
            return "Server IP is required.";
        }

        if (requireDatabase && string.IsNullOrWhiteSpace(endpoint.DatabaseName))
        {
            return "Database name is required.";
        }

        if (requireDatabase && !DatabaseNamePattern.IsMatch(endpoint.DatabaseName.Trim()))
        {
            return "Database name may contain letters, numbers, underscore, and hyphen only.";
        }

        if (!endpoint.IntegratedSecurity && string.IsNullOrWhiteSpace(endpoint.UserId))
        {
            return "User ID is required unless Windows authentication is used.";
        }

        return null;
    }

    private static bool SameDatabase(DatabaseCopyEndpoint source, DatabaseCopyEndpoint destination) =>
        string.Equals(source.Server.Trim(), destination.Server.Trim(), StringComparison.OrdinalIgnoreCase)
        && string.Equals(source.DatabaseName.Trim(), destination.DatabaseName.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool IsMissingDatabase(Exception ex) =>
        ex is SqlException sql && (sql.Number == 4060 || sql.Message.Contains("Cannot open database", StringComparison.OrdinalIgnoreCase));

    private static string Describe(DatabaseCopyEndpoint endpoint)
    {
        var hint = string.IsNullOrWhiteSpace(endpoint.DatabaseHint) ? endpoint.DatabaseName : endpoint.DatabaseHint.Trim();
        return $"{hint} ({endpoint.Server} / {endpoint.DatabaseName})";
    }

    private static string DescribeFailure(Exception ex)
    {
        var messages = new List<string>();
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (!string.IsNullOrWhiteSpace(current.Message)
                && !messages.Contains(current.Message, StringComparer.OrdinalIgnoreCase))
            {
                messages.Add(current.Message.Trim());
            }
        }

        return messages.Count == 0
            ? "An unknown database error occurred."
            : string.Join(" ", messages);
    }

    private static string Sanitize(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "An unknown database error occurred.";
        }

        return message
            .Replace("Password=", "Password=***;", StringComparison.OrdinalIgnoreCase)
            .Replace("Pwd=", "Pwd=***;", StringComparison.OrdinalIgnoreCase);
    }

    private static DatabaseEndpointTestResult FailTest(string message) =>
        new() { Success = false, Message = message };

    private static DatabaseCopyResult FailCopy(string message, List<string> log)
    {
        log.Add(message);
        return new DatabaseCopyResult
        {
            Success = false,
            Message = message,
            Log = log
        };
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Temp cleanup is best-effort.
        }
    }
}
