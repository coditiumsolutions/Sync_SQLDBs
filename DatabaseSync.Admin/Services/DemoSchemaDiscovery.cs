using DatabaseSync.Core.DTOs;
using DatabaseSync.Core.Interfaces;
using DatabaseSync.Core.Models;

namespace DatabaseSync.Admin.Services;

/// <summary>
/// Fake table catalog for local UI screenshots. Activated only when SYNC_DEMO_SCHEMA=1.
/// </summary>
public sealed class DemoSchemaDiscovery : ISchemaDiscoveryService
{
    private static readonly IReadOnlyList<TableCatalogEntry> DemoTables =
    [
        new() { SchemaName = "dbo", TableName = "Customers", HasPrimaryKey = true, ApproximateRowCount = 12_040 },
        new() { SchemaName = "dbo", TableName = "Orders", HasPrimaryKey = true, ApproximateRowCount = 88_412 },
        new() { SchemaName = "dbo", TableName = "OrderLines", HasPrimaryKey = true, ApproximateRowCount = 241_903 },
        new() { SchemaName = "dbo", TableName = "Products", HasPrimaryKey = true, ApproximateRowCount = 3_180 },
        new() { SchemaName = "dbo", TableName = "AuditLog", HasPrimaryKey = false, ApproximateRowCount = 1_002_441 },
        new() { SchemaName = "sales", TableName = "Invoices", HasPrimaryKey = true, ApproximateRowCount = 54_220 }
    ];

    public Task<IReadOnlyList<TableCatalogEntry>> ListTablesAsync(
        string connectionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DemoTables);

    public Task<IReadOnlyList<TableSchema>> GetTablesForSyncAsync(
        string sourceConnectionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<TableSchema>>([]);
}
