using System.Security.Claims;
using DatabaseSync.Admin.Services;
using DatabaseSync.Core.Interfaces;
using DatabaseSync.Infrastructure;
using Microsoft.AspNetCore.Authentication.Cookies;

Directory.SetCurrentDirectory(AppContext.BaseDirectory);

// IIS out-of-process (ANCM) sets ASPNETCORE_PORT and probes http://127.0.0.1:{port}.
// If Kestrel listens elsewhere (e.g. localhost:5000), IIS returns HTTP 502.5.
var iisPort = Environment.GetEnvironmentVariable("ASPNETCORE_PORT");
if (!string.IsNullOrWhiteSpace(iisPort))
{
    Environment.SetEnvironmentVariable("ASPNETCORE_URLS", $"http://127.0.0.1:{iisPort}");
}

var builder = WebApplication.CreateBuilder(args);

if (!string.IsNullOrWhiteSpace(iisPort))
{
    builder.WebHost.UseUrls($"http://127.0.0.1:{iisPort}");
    builder.WebHost.PreferHostingUrls(true);
}
else if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("APP_POOL_ID"))
         && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_IIS_PHYSICAL_PATH")))
{
    builder.WebHost.UseUrls(builder.Configuration["Urls"] ?? "http://0.0.0.0:5088");
}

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
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.Cookie.Name = "Coditium.SyncAdmin";
    });

builder.Services.AddAuthorization();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<IWorkerServiceControl, WorkerServiceControl>();
builder.Services.AddSingleton<ManualSyncHost>();
builder.Services.AddSingleton<AuditService>();
builder.Services.AddScoped<ActiveInstanceInfo>();
builder.Services.AddDatabaseSyncInfrastructure(builder.Configuration);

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
}

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();

app.Run();
