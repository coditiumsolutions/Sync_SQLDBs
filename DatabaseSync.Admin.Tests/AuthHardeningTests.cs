using DatabaseSync.Core.Models.Management;
using DatabaseSync.Infrastructure.Configuration;
using DatabaseSync.Infrastructure.Management;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DatabaseSync.Admin.Tests;

public class AuthHardeningTests
{
    [Fact]
    public void PasswordHasher_uses_salted_pbkdf2_and_rejects_wrong_password()
    {
        var (hash, salt) = PasswordHasher.HashPassword("correct horse battery");
        Assert.False(string.IsNullOrWhiteSpace(hash));
        Assert.False(string.IsNullOrWhiteSpace(salt));
        Assert.NotEqual(hash, salt);
        Assert.True(PasswordHasher.Verify("correct horse battery", hash, salt));
        Assert.False(PasswordHasher.Verify("wrong password", hash, salt));
        Assert.False(PasswordHasher.Verify("", hash, salt));
    }

    [Fact]
    public void PasswordHasher_produces_distinct_salts()
    {
        var a = PasswordHasher.HashPassword("same-password");
        var b = PasswordHasher.HashPassword("same-password");
        Assert.NotEqual(a.Salt, b.Salt);
        Assert.NotEqual(a.Hash, b.Hash);
        Assert.True(PasswordHasher.Verify("same-password", a.Hash, a.Salt));
        Assert.True(PasswordHasher.Verify("same-password", b.Hash, b.Salt));
    }

    [Fact]
    public async Task ManagementStore_counts_recent_failed_logins_for_lockout()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mgmt-auth-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "management.db");
        try
        {
            var store = new SqliteManagementStore(
                Options.Create(new ManagementDbOptions { FilePath = path }),
                Options.Create(new SyncConfigStoreOptions { FilePath = Path.Combine(dir, "sync-config.json") }),
                NullLogger<SqliteManagementStore>.Instance);
            await store.InitializeAsync();

            for (var i = 0; i < 3; i++)
            {
                await store.RecordLoginAttemptAsync(new LoginAttemptRecord
                {
                    UserName = "admin",
                    Succeeded = false,
                    Detail = "fail",
                    CreatedAtUtc = DateTimeOffset.UtcNow
                });
            }

            await store.RecordLoginAttemptAsync(new LoginAttemptRecord
            {
                UserName = "admin",
                Succeeded = true,
                Detail = "ok",
                CreatedAtUtc = DateTimeOffset.UtcNow
            });

            Assert.Equal(3, await store.CountRecentFailedLoginsAsync("admin", TimeSpan.FromMinutes(15)));
            Assert.Equal(0, await store.CountRecentFailedLoginsAsync("other", TimeSpan.FromMinutes(15)));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best effort */ }
        }
    }
}
