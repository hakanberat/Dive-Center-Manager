using Dapper;
using DiveCenterManager.Tests.Infrastructure;
using Microsoft.Data.SqlClient;

namespace DiveCenterManager.Tests.Database;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DatabaseInstallationTests
{
    private readonly TestDatabaseFixture _fixture;

    public DatabaseInstallationTests(TestDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task CleanInstall_CreatesSchemaHistoryAndReferenceDataOnly()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("CleanInstall");

        await _fixture.Manager.VerifyAsync(
            databaseName,
            _fixture.VerifyScriptPath);

        await using var connection =
            new SqlConnection(_fixture.ConnectionString(databaseName));

        var migrations = await connection.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM dbo.__SchemaMigrations;");
        var users = await connection.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM dbo.AppUsers;");
        var reservations = await connection.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM dbo.Reservations;");
        var transactions = await connection.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM dbo.Transactions;");
        var currencies = await connection.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM dbo.Currencies;");

        Assert.Equal(4, migrations);
        Assert.Equal(0, users);
        Assert.Equal(0, reservations);
        Assert.Equal(0, transactions);
        Assert.Equal(4, currencies);
    }

    [Fact]
    public async Task Install_CanBeRepeatedWithoutDuplicatingHistoryOrSeeds()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("RepeatInstall");

        await _fixture.Manager.InstallAsync(
            databaseName,
            _fixture.ScriptsDirectory);

        await using var connection =
            new SqlConnection(_fixture.ConnectionString(databaseName));

        var result = await connection.QuerySingleAsync<(int Migrations,
            int Currencies, int Roles, int Categories)>("""
            SELECT
                (SELECT COUNT(*) FROM dbo.__SchemaMigrations),
                (SELECT COUNT(*) FROM dbo.Currencies),
                (SELECT COUNT(*) FROM dbo.Roles),
                (SELECT COUNT(*) FROM dbo.TransactionCategories);
            """);

        Assert.Equal(4, result.Migrations);
        Assert.Equal(4, result.Currencies);
        Assert.Equal(3, result.Roles);
        Assert.Equal(9, result.Categories);
    }

    [Fact]
    public async Task Migration004_CreatesRequiredConstraintsIndexesAndTrigger()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("Migration004");

        await using var connection =
            new SqlConnection(_fixture.ConnectionString(databaseName));

        var indexes = await connection.QueryAsync<string>("""
            SELECT name
            FROM sys.indexes
            WHERE object_id IN
            (
                OBJECT_ID(N'dbo.Reservations'),
                OBJECT_ID(N'dbo.TransactionCategories')
            );
            """);

        var constraints = await connection.QueryAsync<string>("""
            SELECT name FROM sys.check_constraints
            WHERE name LIKE N'CK[_]Reservations[_]%'
               OR name = N'CK_AppUsers_SecurityVersion';
            """);

        var triggerExists = await connection.QuerySingleAsync<bool>("""
            SELECT CASE WHEN OBJECT_ID(
                N'dbo.TR_AppUsers_KeepActiveAdmin', N'TR') IS NULL
                THEN CAST(0 AS bit) ELSE CAST(1 AS bit) END;
            """);

        Assert.Contains("UX_Reservations_ActiveBoatDate", indexes);
        Assert.Contains("UX_Reservations_ActiveStaffDate", indexes);
        Assert.Contains("UX_TransactionCategories_NameType", indexes);
        Assert.Contains("CK_Reservations_TotalCalculation", constraints);
        Assert.Contains("CK_AppUsers_SecurityVersion", constraints);
        Assert.True(triggerExists);
    }

    [Fact]
    public async Task Migration004_StopsSafelyWhenExistingReservationsConflict()
    {
        var databaseName = await _fixture.CreateDatabaseAsync(
            "ConflictMigration",
            "003_SeedData.sql");

        var references = await _fixture.SeedReservationReferencesAsync(
            databaseName);

        await using (var connection =
                     new SqlConnection(_fixture.ConnectionString(databaseName)))
        {
            const string sql = """
                INSERT dbo.Reservations
                    (ReservationDate, StartTime, ActivityId, DiveSiteId,
                     BoatId, StaffId, ParticipantCount, Status, UnitPrice,
                     CurrencyId, TotalAmount, Notes)
                VALUES
                    ('2030-06-01', '09:00', @ActivityId, @DiveSiteId,
                     @BoatId, @StaffId, 1, N'Pending', 125.50,
                     @CurrencyId, 125.50, NULL),
                    ('2030-06-01', '14:00', @ActivityId, @DiveSiteId,
                     @BoatId, NULL, 1, N'Confirmed', 125.50,
                     @CurrencyId, 125.50, NULL);
                """;

            await connection.ExecuteAsync(sql, references);
        }

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            _fixture.Manager.InstallAsync(
                databaseName,
                _fixture.ScriptsDirectory));

        Assert.Equal(51000, exception.Number);

        await using var verificationConnection =
            new SqlConnection(_fixture.ConnectionString(databaseName));

        var migrationRecorded =
            await verificationConnection.QuerySingleAsync<int>("""
                SELECT COUNT(*) FROM dbo.__SchemaMigrations
                WHERE ScriptName = N'004_SecurityAndIntegrityConstraints.sql';
                """);
        var indexCreated =
            await verificationConnection.QuerySingleAsync<int>("""
                SELECT COUNT(*) FROM sys.indexes
                WHERE object_id = OBJECT_ID(N'dbo.Reservations')
                  AND name = N'UX_Reservations_ActiveBoatDate';
                """);

        Assert.Equal(0, migrationRecorded);
        Assert.Equal(0, indexCreated);
    }

    [Fact]
    public async Task Backup_CanBeVerifiedAndRestoredToAnotherIsolatedDatabase()
    {
        var sourceDatabase =
            await _fixture.CreateDatabaseAsync("BackupSource");
        var restoredDatabase =
            _fixture.NewDatabaseName("BackupRestored");

        await using (var sourceConnection =
                     new SqlConnection(_fixture.ConnectionString(sourceDatabase)))
        {
            await sourceConnection.ExecuteAsync("""
                INSERT dbo.Currencies (Code, Name, Symbol, IsActive)
                VALUES (N'TST', N'Test Currency', N'¤', 1);
                """);
        }

        var backupPath = await _fixture.Manager.BackupAsync(
            sourceDatabase,
            backupPath: null);
        _fixture.TrackBackup(backupPath);

        await _fixture.Manager.RestoreAsync(
            restoredDatabase,
            backupPath,
            replaceExisting: false);
        await _fixture.Manager.VerifyAsync(
            restoredDatabase,
            _fixture.VerifyScriptPath);

        await using var restoredConnection =
            new SqlConnection(_fixture.ConnectionString(restoredDatabase));

        var restoredRows = await restoredConnection.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM dbo.Currencies WHERE Code = N'TST';");

        Assert.Equal(1, restoredRows);
    }
}
