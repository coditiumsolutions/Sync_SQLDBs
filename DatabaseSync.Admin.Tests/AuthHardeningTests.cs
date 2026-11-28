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
    public async Task ManagementStore_seeds_default_Admin_with_hashed_Admin_password()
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

            var user = await store.GetUserByUserNameAsync("Admin");
            Assert.NotNull(user);
            Assert.Equal("Admin", user.UserName);
            Assert.Equal("Admin", user.Role);
            Assert.True(user.IsActive);
            Assert.False(string.IsNullOrWhiteSpace(user.PasswordHash));
            Assert.False(string.IsNullOrWhiteSpace(user.PasswordSalt));
            Assert.NotEqual("Admin", user.PasswordHash);
            Assert.True(PasswordHasher.Verify("Admin", user.PasswordHash, user.PasswordSalt));
            Assert.False(PasswordHasher.Verify("wrong", user.PasswordHash, user.PasswordSalt));
            Assert.Null(await store.GetUserByUserNameAsync("missing"));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best effort */ }
        }
    }
}
