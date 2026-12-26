using DatabaseSync.Admin.Pages;

namespace DatabaseSync.Admin.Pages;

public sealed class DatabaseCopyEndpointFieldsModel
{
    public string Prefix { get; set; } = string.Empty;

    public DatabaseOperationsModel.EndpointInput Input { get; set; } = new();

    public List<DatabaseOperationsModel.SavedDatabaseOption> SavedDatabases { get; set; } = [];
}
