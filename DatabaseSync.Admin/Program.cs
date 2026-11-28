using DatabaseSync.Admin.Services;
using DatabaseSync.Core.Interfaces;
using DatabaseSync.Infrastructure;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;

Directory.SetCurrentDirectory(AppContext.BaseDirectory);

var builder = WebApplication.CreateBuilder(args);

// Bind to all interfaces so the Admin UI is reachable on the server LAN/VPN.
builder.WebHost.UseUrls(builder.Configuration["Urls"] ?? "http://0.0.0.0:5088");

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToPage("/Login");
    options.Conventions.AllowAnonymousToPage("/Error");
});

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login";
        options.LogoutPath = "/Logout";
        options.AccessDeniedPath = "/Login";
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.Cookie.Name = "Coditium.SyncAdmin";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.IsEssential = true;
    });

// In Development over plain HTTP, Secure cookies would never stick.
if (builder.Environment.IsDevelopment())
{
    builder.Services.PostConfigure<CookieAuthenticationOptions>(
        CookieAuthenticationDefaults.AuthenticationScheme,
        options => options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);
}

builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "RequestVerificationToken";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
});
if (builder.Environment.IsDevelopment())
{
    builder.Services.PostConfigure<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions>(options =>
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);
}
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<IWorkerServiceControl, WorkerServiceControl>();
builder.Services.AddSingleton<ManualSyncHost>();
builder.Services.AddSingleton<AuditService>();
builder.Services.AddScoped<ActiveInstanceInfo>();
builder.Services.AddDatabaseSyncInfrastructure(builder.Configuration);

// Local screenshot / UI demos only — never on by default.
if (string.Equals(Environment.GetEnvironmentVariable("SYNC_DEMO_SCHEMA"), "1", StringComparison.Ordinal))
{
    var existing = builder.Services.FirstOrDefault(d => d.ServiceType == typeof(ISchemaDiscoveryService));
    if (existing is not null)
    {
        builder.Services.Remove(existing);
    }

    builder.Services.AddSingleton<ISchemaDiscoveryService, DemoSchemaDiscovery>();
}

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var management = scope.ServiceProvider.GetRequiredService<IManagementStore>();
    await management.InitializeAsync();
    var projects = scope.ServiceProvider.GetRequiredService<IProjectStore>();
    await projects.InitializeAsync();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

// management.db / synchronization.db live beside the process, not under wwwroot —
// still refuse any attempt to fetch them (or bootstrap password files) by URL.
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? string.Empty;
    if (path.EndsWith(".db", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".db-wal", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".db-shm", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith("admin-bootstrap.txt", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    await next();
});

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();

app.Run();
