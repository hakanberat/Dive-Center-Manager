using Dapper;
using DiveCenterManager.Tests.Infrastructure;
using DiveCenterManager.ViewModels;
using Microsoft.Data.SqlClient;

namespace DiveCenterManager.Tests.Services;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AppUserServiceTests
{
    private readonly TestDatabaseFixture _fixture;

    public AppUserServiceTests(TestDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task InitialAdminCreation_IsAtomicUnderConcurrency()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("ConcurrentAdmin");
        var service = _fixture.AppUsers(databaseName);

        var attempts = await Task.WhenAll(
            service.TryCreateInitialAdminAsync(
                "admin-one", "Admin1!SecurePassword", "Admin One"),
            service.TryCreateInitialAdminAsync(
                "admin-two", "Admin2!SecurePassword", "Admin Two"));

        await using var connection =
            new SqlConnection(_fixture.ConnectionString(databaseName));
        var activeAdmins = await connection.QuerySingleAsync<int>("""
            SELECT COUNT(*) FROM dbo.AppUsers
            WHERE SystemRole = N'Admin' AND IsActive = 1;
            """);

        Assert.Equal(1, attempts.Count(value => value));
        Assert.Equal(1, activeAdmins);
    }

    [Fact]
    public async Task LastActiveAdmin_CannotBeDeactivatedOrDemoted()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("LastAdmin");
        var service = _fixture.AppUsers(databaseName);

        Assert.True(await service.TryCreateInitialAdminAsync(
            "only-admin", "Admin1!SecurePassword", "Only Admin"));

        await using var connection =
            new SqlConnection(_fixture.ConnectionString(databaseName));
        var id = await connection.QuerySingleAsync<int>(
            "SELECT Id FROM dbo.AppUsers WHERE Username = N'only-admin';");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ToggleActiveStatusAsync(id));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateAsync(new AppUserEditViewModel
            {
                Id = id,
                Username = "only-admin",
                DisplayName = "Only Admin",
                SystemRole = "User"
            }));

        var sqlException = await Assert.ThrowsAsync<SqlException>(() =>
            connection.ExecuteAsync("""
                UPDATE dbo.AppUsers SET IsActive = 0 WHERE Id = @Id;
                """, new { Id = id }));

        Assert.Equal(51004, sqlException.Number);
    }

    [Fact]
    public async Task UserStateChanges_IncrementSecurityVersion()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("SecurityVersion");
        var service = _fixture.AppUsers(databaseName);

        Assert.True(await service.TryCreateInitialAdminAsync(
            "admin", "Admin1!SecurePassword", "Admin"));
        var userId = await service.CreateAsync(
            "user", "User1!SecurePassword", "User", "User");

        var before = await service.GetAuthenticationUserByIdAsync(userId);
        Assert.NotNull(before);

        Assert.True(await service.ToggleActiveStatusAsync(userId));
        var after = await service.GetAuthenticationUserByIdAsync(userId);

        Assert.NotNull(after);
        Assert.False(after.IsActive);
        Assert.Equal(before.SecurityVersion + 1, after.SecurityVersion);
    }
}
