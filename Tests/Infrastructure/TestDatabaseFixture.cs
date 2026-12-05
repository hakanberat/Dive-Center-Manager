using System.Collections.Concurrent;
using Dapper;
using DiveCenterManager.Data;
using DiveCenterManager.DatabaseTools;
using DiveCenterManager.Models;
using DiveCenterManager.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace DiveCenterManager.Tests.Infrastructure;

public sealed class TestDatabaseFixture : IAsyncLifetime
{
    private const string LocalMasterConnectionString =
        @"Server=(local)\SQLEXPRESS;Database=master;Integrated Security=True;Encrypt=False;TrustServerCertificate=False;Connect Timeout=15;Application Name=DiveCenterManager.Tests";

    private readonly ConcurrentDictionary<string, byte> _databases = [];
    private readonly ConcurrentDictionary<string, byte> _backupFiles = [];
    private readonly ConcurrentDictionary<string, byte> _temporaryDirectories = [];

    public string ProjectRoot { get; } = FindProjectRoot();

    public string ScriptsDirectory => Path.Combine(ProjectRoot, "Database");

    public string VerifyScriptPath =>
        Path.Combine(ScriptsDirectory, "VerifyDatabase.sql");

    public DatabaseManager Manager { get; } =
        new(GetMasterConnectionString(), testing: true);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        List<Exception> cleanupFailures = [];

        foreach (var databaseName in _databases.Keys.OrderDescending())
        {
            try
            {
                await Manager.DropDatabaseAsync(databaseName);
            }
            catch (Exception ex)
            {
                cleanupFailures.Add(new InvalidOperationException(
                    $"Could not remove isolated test database {databaseName}.",
                    ex));
            }
        }

        foreach (var backupFile in _backupFiles.Keys)
        {
            try
            {
                if (File.Exists(backupFile))
                {
                    File.Delete(backupFile);
                }
            }
            catch (Exception ex)
            {
                cleanupFailures.Add(new InvalidOperationException(
                    $"Could not remove test backup {backupFile}.",
                    ex));
            }
        }

        foreach (var directory in _temporaryDirectories.Keys)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (Exception ex)
            {
                cleanupFailures.Add(new InvalidOperationException(
                    $"Could not remove test directory {directory}.",
                    ex));
            }
        }

        if (cleanupFailures.Count > 0)
        {
            throw new AggregateException(cleanupFailures);
        }
    }

    public string NewDatabaseName(string purpose)
    {
        var safePurpose = new string(
            purpose.Where(char.IsLetterOrDigit).Take(24).ToArray());

        var databaseName =
            $"{DatabaseManager.TestDatabasePrefix}{safePurpose}_{Guid.NewGuid():N}";

        _databases.TryAdd(databaseName, 0);
        return databaseName;
    }

    public async Task<string> CreateDatabaseAsync(
        string purpose,
        string? lastScript = null)
    {
        var databaseName = NewDatabaseName(purpose);
        await Manager.InstallAsync(
            databaseName,
            ScriptsDirectory,
            lastScript);
        return databaseName;
    }

    public string ConnectionString(string databaseName) =>
        Manager.BuildConnectionString(databaseName);

    public SqlConnectionFactory ConnectionFactory(string databaseName)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    ConnectionString(databaseName)
            })
            .Build();

        return new SqlConnectionFactory(configuration);
    }

    public AppUserService AppUsers(string databaseName) =>
        new(
            ConnectionFactory(databaseName),
            new PasswordHasher<AppUser>());

    public ReservationService Reservations(string databaseName) =>
        new(ConnectionFactory(databaseName));

    public TransactionService Transactions(string databaseName) =>
        new(ConnectionFactory(databaseName));

    public void TrackBackup(string backupPath) =>
        _backupFiles.TryAdd(backupPath, 0);

    public string CreateTemporaryDirectory(string purpose)
    {
        var safePurpose = new string(
            purpose.Where(char.IsLetterOrDigit).Take(24).ToArray());
        var directory = Path.Combine(
            ProjectRoot,
            "TestResults",
            "Runs",
            "Temporary",
            $"{safePurpose}_{Guid.NewGuid():N}");

        Directory.CreateDirectory(directory);
        _temporaryDirectories.TryAdd(directory, 0);
        return directory;
    }

    public async Task<TestReferenceData> SeedReservationReferencesAsync(
        string databaseName,
        int boatCapacity = 12,
        bool active = true)
    {
        const string sql = """
            DECLARE @CurrencyId int =
                (SELECT Id FROM dbo.Currencies WHERE Code = N'TRY');

            INSERT dbo.Activities
                (Name, DefaultPrice, CurrencyId, Description, IsActive)
            VALUES (N'Test Activity', 125.50, @CurrencyId, NULL, @IsActive);
            DECLARE @ActivityId int = SCOPE_IDENTITY();

            INSERT dbo.DiveSites
                (Name, Location, Latitude, Longitude, MaximumDepthMeters,
                 Description, IsActive)
            VALUES (N'Test Site', NULL, NULL, NULL, 30, NULL, @IsActive);
            DECLARE @DiveSiteId int = SCOPE_IDENTITY();

            INSERT dbo.Boats
                (Name, RegistrationNumber, Capacity, Notes, IsActive)
            VALUES (N'Test Boat', NULL, @BoatCapacity, NULL, @IsActive);
            DECLARE @BoatId int = SCOPE_IDENTITY();

            INSERT dbo.Staff
                (FirstName, LastName, Phone, Email, CertificationAgency,
                 InstructorNumber, Notes, IsActive)
            VALUES (N'Test', N'Staff', NULL, NULL, NULL, NULL, NULL, @IsActive);
            DECLARE @StaffId int = SCOPE_IDENTITY();

            SELECT @CurrencyId AS CurrencyId, @ActivityId AS ActivityId,
                   @DiveSiteId AS DiveSiteId, @BoatId AS BoatId,
                   @StaffId AS StaffId;
            """;

        await using var connection =
            new SqlConnection(ConnectionString(databaseName));

        return await connection.QuerySingleAsync<TestReferenceData>(
            sql,
            new { BoatCapacity = boatCapacity, IsActive = active });
    }

    private static string FindProjectRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(
                    directory.FullName,
                    "DiveCenterManager.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            "Could not locate the DiveCenterManager project root.");
    }

    private static string GetMasterConnectionString()
    {
        var configuredConnection = Environment.GetEnvironmentVariable(
            "DCM_TEST_SQL_MASTER_CONNECTION");

        if (string.IsNullOrWhiteSpace(configuredConnection))
        {
            return LocalMasterConnectionString;
        }

        if (!string.Equals(
                Environment.GetEnvironmentVariable(
                    "DCM_TEST_SQL_ISOLATED"),
                "true",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "External SQL test connections require DCM_TEST_SQL_ISOLATED=true.");
        }

        var builder = new SqlConnectionStringBuilder(configuredConnection);
        var allowedDataSources = new[]
        {
            "127.0.0.1,1433",
            "localhost,1433"
        };

        if (!allowedDataSources.Contains(
                builder.DataSource,
                StringComparer.OrdinalIgnoreCase) ||
            !string.Equals(
                builder.InitialCatalog,
                "master",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "CI SQL tests are restricted to the local isolated container on port 1433 and the master catalog.");
        }

        return builder.ConnectionString;
    }
}

public sealed record TestReferenceData(
    int CurrencyId,
    int ActivityId,
    int DiveSiteId,
    int BoatId,
    int StaffId);

[CollectionDefinition(Name)]
public sealed class SqlServerCollection :
    ICollectionFixture<TestDatabaseFixture>
{
    public const string Name = "Isolated SQL Server";
}
