using System.ComponentModel.DataAnnotations;
using DatabaseSync.Admin.Services;
using DatabaseSync.Core.Interfaces;
using DatabaseSync.Core.Models;
using DatabaseSync.Core.Models.Management;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseSync.Admin.Pages;

public class DatabaseOperationsModel : PageModel
{
    private readonly IDatabaseCopyService _copyService;
    private readonly IProjectStore _projectStore;
    private readonly AuditService _audit;

    public DatabaseOperationsModel(
        IDatabaseCopyService copyService,
        IProjectStore projectStore,
        AuditService audit)
    {
        _copyService = copyService;
        _projectStore = projectStore;
        _audit = audit;
    }

    [BindProperty]
    public EndpointInput Source { get; set; } = new();

    [BindProperty]
    public EndpointInput Destination { get; set; } = new();

    [BindProperty]
    public bool ReplaceExistingDestination { get; set; }

    public List<SavedDatabaseOption> SavedDatabases { get; private set; } = [];

    public DatabaseCopyResult? CopyResult { get; private set; }

    public string? SourceTestMessage { get; private set; }

    public bool? SourceTestOk { get; private set; }

    public string? DestinationTestMessage { get; private set; }

    public bool? DestinationTestOk { get; private set; }

    public async Task OnGetAsync()
    {
        await LoadSavedDatabasesAsync().ConfigureAwait(false);
    }

    public async Task<IActionResult> OnPostTestAsync()
    {
        await LoadSavedDatabasesAsync().ConfigureAwait(false);
        await ResolveSavedPasswordsAsync().ConfigureAwait(false);

        if (!TryValidateModel(Source, nameof(Source)) | !TryValidateModel(Destination, nameof(Destination)))
        {
            return Page();
        }

        var sourceTest = await _copyService.TestEndpointAsync(Source.ToEndpoint(), connectToMasterIfDatabaseMissing: false)
            .ConfigureAwait(false);
        SourceTestOk = sourceTest.Success;
        SourceTestMessage = sourceTest.Message;

        var destTest = await _copyService.TestEndpointAsync(Destination.ToEndpoint(), connectToMasterIfDatabaseMissing: true)
            .ConfigureAwait(false);
        DestinationTestOk = destTest.Success;
        DestinationTestMessage = destTest.Message;

        return Page();
    }

    public async Task<IActionResult> OnPostCopyAsync()
    {
        await LoadSavedDatabasesAsync().ConfigureAwait(false);
        await ResolveSavedPasswordsAsync().ConfigureAwait(false);

        if (!TryValidateModel(Source, nameof(Source)) | !TryValidateModel(Destination, nameof(Destination)))
        {
            return Page();
        }

        CopyResult = await _copyService.CopyAsync(new DatabaseCopyRequest
        {
            Source = Source.ToEndpoint(),
            Destination = Destination.ToEndpoint(),
            ReplaceExistingDestination = ReplaceExistingDestination
        }).ConfigureAwait(false);

        await _audit.WriteAsync(
            User,
            CopyResult.Success ? "DatabaseCopySucceeded" : "DatabaseCopyFailed",
            "DatabaseOperations",
            $"{Source.DatabaseName}@{Source.Server} -> {Destination.DatabaseName}@{Destination.Server}: {CopyResult.Message}")
            .ConfigureAwait(false);

        if (CopyResult.Success)
        {
            TempData["StatusMessage"] = CopyResult.Message;
        }
        else
        {
            TempData["ErrorMessage"] = CopyResult.Message;
        }

        return Page();
    }

    private async Task LoadSavedDatabasesAsync()
    {
        var projects = await _projectStore.ListProjectsAsync().ConfigureAwait(false);
        SavedDatabases = projects
            .SelectMany(project => project.Databases.Select(db => new SavedDatabaseOption
            {
                Id = db.Id,
                Label = $"{project.Name} · {(string.IsNullOrWhiteSpace(db.DatabaseHint) ? db.DatabaseName : db.DatabaseHint)} · {db.ServerIp} / {db.DatabaseName}",
                DatabaseHint = string.IsNullOrWhiteSpace(db.DatabaseHint) ? db.DatabaseName : db.DatabaseHint,
                DatabaseName = db.DatabaseName,
                Server = db.ServerIp,
                UserId = db.UserId ?? string.Empty,
                IntegratedSecurity = db.IntegratedSecurity
            }))
            .OrderBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task ResolveSavedPasswordsAsync()
    {
        await ApplySavedPasswordAsync(Source).ConfigureAwait(false);
        await ApplySavedPasswordAsync(Destination).ConfigureAwait(false);
    }

    private async Task ApplySavedPasswordAsync(EndpointInput input)
    {
        if (input.IntegratedSecurity || !string.IsNullOrEmpty(input.Password) || input.SavedDatabaseId is null or <= 0)
        {
            return;
        }

        var projects = await _projectStore.ListProjectsAsync().ConfigureAwait(false);
        var match = projects.SelectMany(p => p.Databases).FirstOrDefault(db => db.Id == input.SavedDatabaseId);
        if (match is not null)
        {
            input.Password = match.Password;
            if (string.IsNullOrWhiteSpace(input.UserId))
            {
                input.UserId = match.UserId;
            }
        }
    }

    public sealed class SavedDatabaseOption
    {
        public long Id { get; set; }
        public string Label { get; set; } = string.Empty;
        public string DatabaseHint { get; set; } = string.Empty;
        public string DatabaseName { get; set; } = string.Empty;
        public string Server { get; set; } = string.Empty;
        public string UserId { get; set; } = string.Empty;
        public bool IntegratedSecurity { get; set; }
    }

    public sealed class EndpointInput
    {
        public long? SavedDatabaseId { get; set; }

        [Display(Name = "Database Hint")]
        public string DatabaseHint { get; set; } = string.Empty;

        [Required]
        [Display(Name = "Database Name")]
        public string DatabaseName { get; set; } = string.Empty;

        [Required]
        [Display(Name = "Server IP")]
        public string Server { get; set; } = string.Empty;

        [Display(Name = "User ID")]
        public string? UserId { get; set; }

        [Display(Name = "Password")]
        [DataType(DataType.Password)]
        public string? Password { get; set; }

        [Display(Name = "Windows authentication")]
        public bool IntegratedSecurity { get; set; }

        public DatabaseCopyEndpoint ToEndpoint() => new()
        {
            DatabaseHint = DatabaseHint?.Trim() ?? string.Empty,
            DatabaseName = DatabaseName?.Trim() ?? string.Empty,
            Server = Server?.Trim() ?? string.Empty,
            UserId = UserId?.Trim(),
            Password = Password,
            IntegratedSecurity = IntegratedSecurity,
            Encrypt = true,
            TrustServerCertificate = true,
            ConnectionTimeoutSeconds = 30
        };
    }
}
