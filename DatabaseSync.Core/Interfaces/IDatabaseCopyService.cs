using DatabaseSync.Core.Models;

namespace DatabaseSync.Core.Interfaces;

public interface IDatabaseCopyService
{
    Task<DatabaseEndpointTestResult> TestEndpointAsync(
        DatabaseCopyEndpoint endpoint,
        bool connectToMasterIfDatabaseMissing,
        CancellationToken cancellationToken = default);

    Task<DatabaseCopyResult> CopyAsync(
        DatabaseCopyRequest request,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default);
}
