using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace DiveCenterManager.DatabaseTools;

public sealed class DatabaseManager
{
    public const string TestDatabasePrefix = "DiveCenterManager_Test_";

    private static readonly Regex DatabaseNamePattern =
        new("^[A-Za-z][A-Za-z0-9_]{0,127}$", RegexOptions.CultureInvariant);

    private static readonly Regex BatchSeparatorPattern =
        new("^\\s*GO\\s*(?:--.*)?$", RegexOptions.IgnoreCase | RegexOptions.Multiline);

    private readonly string _masterConnectionString;
    private readonly bool _testing;

    public DatabaseManager(string masterConnectionString, bool testing)
    {
        var builder = new SqlConnectionStringBuilder(masterConnectionString);

        if (!string.Equals(
                builder.InitialCatalog,
                "master",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "The administrative connection must target master.");
        }

        if (testing)
        {
            var normalizedServer = builder.DataSource
                .Replace("(local)", ".", StringComparison.OrdinalIgnoreCase)
                .Replace("localhost", ".", StringComparison.OrdinalIgnoreCase);

            var localSqlExpress = string.Equals(
                    normalizedServer,
                    @".\SQLEXPRESS",
                    StringComparison.OrdinalIgnoreCase) &&
                builder.IntegratedSecurity;

            var isolatedContainer =
                (string.Equals(
                     builder.DataSource,
                     "127.0.0.1,1433",
                     StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(
                     builder.DataSource,
                     "localhost,1433",
                     StringComparison.OrdinalIgnoreCase)) &&
                !builder.IntegratedSecurity &&
                !string.IsNullOrWhiteSpace(builder.UserID) &&
                !string.IsNullOrWhiteSpace(builder.Password);

            if (!localSqlExpress && !isolatedContainer)
            {
                throw new InvalidOperationException(
                    "Testing is restricted to local SQLEXPRESS or the local isolated SQL container.");
            }
        }
        else if (!builder.Encrypt || builder.TrustServerCertificate)
        {
            throw new InvalidOperationException(
                "Non-testing database administration requires encrypted SQL with certificate validation.");
        }

        _masterConnectionString = builder.ConnectionString;
        _testing = testing;
    }

    public async Task InstallAsync(
        string databaseName,
        string scriptsDirectory,
        string? lastScript = null,
        CancellationToken cancellationToken = default)
    {
        ValidateDatabaseName(databaseName);

        var scripts = Directory
            .EnumerateFiles(scriptsDirectory, "*.sql")
            .Where(path => Regex.IsMatch(
                Path.GetFileName(path),
                "^[0-9]{3}_.+[.]sql$",
                RegexOptions.CultureInvariant))
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .ToArray();

        if (scripts.Length == 0 ||
            Path.GetFileName(scripts[0]) != "001_CreateDatabase.sql")
        {
            throw new InvalidOperationException(
                "The database script sequence must start with 001_CreateDatabase.sql.");
        }

        var createScript = await File.ReadAllTextAsync(
            scripts[0],
            cancellationToken);

        createScript = createScript.Replace(
            "$(DatabaseName)",
            databaseName,
            StringComparison.Ordinal);

        await using (var master = new SqlConnection(_masterConnectionString))
        {
            await master.OpenAsync(cancellationToken);
            await ExecuteBatchesAsync(
                master,
                transaction: null,
                createScript,
                cancellationToken);
        }

        await using var connection =
            new SqlConnection(BuildConnectionString(databaseName));

        await connection.OpenAsync(cancellationToken);
        await EnsureMigrationHistoryAsync(connection, cancellationToken);
        await RecordOrValidateMigrationAsync(
            connection,
            scripts[0],
            cancellationToken);

        foreach (var scriptPath in scripts.Skip(1))
        {
            var scriptName = Path.GetFileName(scriptPath);

            if (lastScript is not null &&
                string.CompareOrdinal(scriptName, lastScript) > 0)
            {
                break;
            }

            var checksum = await ComputeChecksumAsync(
                scriptPath,
                cancellationToken);

            var appliedChecksum = await GetAppliedChecksumAsync(
                connection,
                scriptName,
                cancellationToken);

            if (appliedChecksum is not null)
            {
                if (!string.Equals(
                        appliedChecksum,
                        checksum,
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"Applied migration checksum mismatch: {scriptName}.");
                }

                continue;
            }

            var script = await File.ReadAllTextAsync(
                scriptPath,
                cancellationToken);

            await using var transaction =
                (SqlTransaction)await connection.BeginTransactionAsync(
                    cancellationToken);

            try
            {
                await ExecuteBatchesAsync(
                    connection,
                    transaction,
                    script,
                    cancellationToken);

                await InsertMigrationAsync(
                    connection,
                    transaction,
                    scriptName,
                    checksum,
                    cancellationToken);

                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                try
                {
                    await transaction.RollbackAsync(cancellationToken);
                }
                catch
                {
                    // XACT_ABORT may already have rolled back the transaction.
                }

                throw;
            }
        }
    }

    public async Task<string> BackupAsync(
        string databaseName,
        string? backupPath,
        CancellationToken cancellationToken = default)
    {
        ValidateDatabaseName(databaseName);

        await using var connection = new SqlConnection(_masterConnectionString);
        await connection.OpenAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(backupPath))
        {
            await using var pathCommand = new SqlCommand(
                "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(4000));",
                connection);

            var defaultPath = (string?)await pathCommand.ExecuteScalarAsync(
                cancellationToken);

            if (string.IsNullOrWhiteSpace(defaultPath))
            {
                throw new InvalidOperationException(
                    "SQL Server did not report a default backup path.");
            }

            backupPath = Path.Combine(
                defaultPath,
                $"{databaseName}_{DateTime.UtcNow:yyyyMMddHHmmss}.bak");
        }

        var sql = $"""
            BACKUP DATABASE {QuoteIdentifier(databaseName)}
            TO DISK = N'{EscapeLiteral(backupPath)}'
            WITH COPY_ONLY, INIT, CHECKSUM;

            RESTORE VERIFYONLY
            FROM DISK = N'{EscapeLiteral(backupPath)}'
            WITH CHECKSUM;
            """;

        await using var command = new SqlCommand(sql, connection)
        {
            CommandTimeout = 300
        };

        await command.ExecuteNonQueryAsync(cancellationToken);
        return backupPath;
    }

    public async Task RestoreAsync(
        string databaseName,
        string backupPath,
        bool replaceExisting,
        CancellationToken cancellationToken = default)
    {
        ValidateDatabaseName(databaseName);

        await using var connection = new SqlConnection(_masterConnectionString);
        await connection.OpenAsync(cancellationToken);

        var fileListSql = $"RESTORE FILELISTONLY FROM DISK = N'{EscapeLiteral(backupPath)}';";
        await using var fileListCommand = new SqlCommand(fileListSql, connection)
        {
            CommandTimeout = 300
        };

        string? dataLogicalName = null;
        string? logLogicalName = null;

        await using (var reader = await fileListCommand.ExecuteReaderAsync(
                         cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var type = reader.GetString(reader.GetOrdinal("Type"));
                var logicalName = reader.GetString(
                    reader.GetOrdinal("LogicalName"));

                if (type == "D" && dataLogicalName is null)
                {
                    dataLogicalName = logicalName;
                }
                else if (type == "L" && logLogicalName is null)
                {
                    logLogicalName = logicalName;
                }
            }
        }

        if (dataLogicalName is null || logLogicalName is null)
        {
            throw new InvalidOperationException(
                "The backup does not contain the expected data and log files.");
        }

        var (dataPath, logPath) = await GetDefaultDataPathsAsync(
            connection,
            cancellationToken);

        await using var existsCommand = new SqlCommand(
            "SELECT CASE WHEN DB_ID(@DatabaseName) IS NULL THEN 0 ELSE 1 END;",
            connection);
        existsCommand.Parameters.AddWithValue("@DatabaseName", databaseName);
        var exists = (int)(await existsCommand.ExecuteScalarAsync(
            cancellationToken) ?? 0) == 1;

        if (exists && !replaceExisting)
        {
            throw new InvalidOperationException(
                "The restore target already exists. Explicit replacement is required.");
        }

        if (exists)
        {
            await DropDatabaseCoreAsync(
                connection,
                databaseName,
                cancellationToken);
        }

        var dataFile = Path.Combine(dataPath, databaseName + ".mdf");
        var logFile = Path.Combine(logPath, databaseName + "_log.ldf");

        var restoreSql = $"""
            RESTORE DATABASE {QuoteIdentifier(databaseName)}
            FROM DISK = N'{EscapeLiteral(backupPath)}'
            WITH
                MOVE N'{EscapeLiteral(dataLogicalName)}' TO N'{EscapeLiteral(dataFile)}',
                MOVE N'{EscapeLiteral(logLogicalName)}' TO N'{EscapeLiteral(logFile)}',
                CHECKSUM,
                RECOVERY;
            """;

        await using var restoreCommand = new SqlCommand(restoreSql, connection)
        {
            CommandTimeout = 300
        };

        await restoreCommand.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task VerifyAsync(
        string databaseName,
        string verifyScriptPath,
        CancellationToken cancellationToken = default)
    {
        ValidateDatabaseName(databaseName);
        var script = await File.ReadAllTextAsync(
            verifyScriptPath,
            cancellationToken);

        await using var connection =
            new SqlConnection(BuildConnectionString(databaseName));
        await connection.OpenAsync(cancellationToken);
        await ExecuteBatchesAsync(
            connection,
            transaction: null,
            script,
            cancellationToken);
    }

    public async Task DropDatabaseAsync(
        string databaseName,
        CancellationToken cancellationToken = default)
    {
        ValidateDatabaseName(databaseName);
        Exception? lastError = null;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            SqlConnection.ClearAllPools();

            try
            {
                await using var connection =
                    new SqlConnection(_masterConnectionString);
                await connection.OpenAsync(cancellationToken);
                await DropDatabaseCoreAsync(
                    connection,
                    databaseName,
                    cancellationToken);
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            SqlConnection.ClearAllPools();

            if (!await DatabaseExistsAsync(databaseName, cancellationToken))
            {
                return;
            }
        }

        throw new InvalidOperationException(
            $"Database could not be removed: {databaseName}.",
            lastError);
    }

    public string BuildConnectionString(string databaseName)
    {
        ValidateDatabaseName(databaseName);
        var builder = new SqlConnectionStringBuilder(_masterConnectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    private void ValidateDatabaseName(string databaseName)
    {
        if (!DatabaseNamePattern.IsMatch(databaseName))
        {
            throw new InvalidOperationException("Invalid database name.");
        }

        if (_testing &&
            !databaseName.StartsWith(
                TestDatabasePrefix,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Testing database names must start with {TestDatabasePrefix}.");
        }
    }

    private static async Task EnsureMigrationHistoryAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            IF OBJECT_ID(N'dbo.__SchemaMigrations', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.__SchemaMigrations
                (
                    ScriptName nvarchar(260) NOT NULL
                        CONSTRAINT PK___SchemaMigrations PRIMARY KEY,
                    Checksum char(64) NOT NULL,
                    AppliedAtUtc datetime2(7) NOT NULL
                        CONSTRAINT DF___SchemaMigrations_AppliedAtUtc
                        DEFAULT SYSUTCDATETIME()
                );
            END;
            """;

        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task RecordOrValidateMigrationAsync(
        SqlConnection connection,
        string scriptPath,
        CancellationToken cancellationToken)
    {
        var scriptName = Path.GetFileName(scriptPath);
        var checksum = await ComputeChecksumAsync(scriptPath, cancellationToken);
        var applied = await GetAppliedChecksumAsync(
            connection,
            scriptName,
            cancellationToken);

        if (applied is null)
        {
            await InsertMigrationAsync(
                connection,
                transaction: null,
                scriptName,
                checksum,
                cancellationToken);
        }
        else if (!string.Equals(applied, checksum, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Applied migration checksum mismatch: {scriptName}.");
        }
    }

    private static async Task<string?> GetAppliedChecksumAsync(
        SqlConnection connection,
        string scriptName,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT Checksum
            FROM dbo.__SchemaMigrations
            WHERE ScriptName = @ScriptName;
            """;

        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@ScriptName", scriptName);
        return (string?)await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task InsertMigrationAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        string scriptName,
        string checksum,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO dbo.__SchemaMigrations (ScriptName, Checksum)
            VALUES (@ScriptName, @Checksum);
            """;

        await using var command = new SqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("@ScriptName", scriptName);
        command.Parameters.AddWithValue("@Checksum", checksum);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteBatchesAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        string script,
        CancellationToken cancellationToken)
    {
        foreach (var batch in BatchSeparatorPattern.Split(script))
        {
            if (string.IsNullOrWhiteSpace(batch))
            {
                continue;
            }

            await using var command = new SqlCommand(batch, connection, transaction)
            {
                CommandTimeout = 300
            };
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task<string> ComputeChecksumAsync(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }

    private static async Task<(string DataPath, string LogPath)>
        GetDefaultDataPathsAsync(
            SqlConnection connection,
            CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(4000)),
                CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(4000));
            """;

        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return (reader.GetString(0), reader.GetString(1));
    }

    private static async Task DropDatabaseCoreAsync(
        SqlConnection connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var identifier = QuoteIdentifier(databaseName);
        var sql = $"""
            IF DB_ID(N'{EscapeLiteral(databaseName)}') IS NOT NULL
            BEGIN
                ALTER DATABASE {identifier}
                    SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE {identifier};
            END;
            """;

        await using var command = new SqlCommand(sql, connection)
        {
            CommandTimeout = 300
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<bool> DatabaseExistsAsync(
        string databaseName,
        CancellationToken cancellationToken)
    {
        await using var connection =
            new SqlConnection(_masterConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(
            "SELECT CASE WHEN DB_ID(@DatabaseName) IS NULL THEN 0 ELSE 1 END;",
            connection);
        command.Parameters.AddWithValue("@DatabaseName", databaseName);

        return (int)(await command.ExecuteScalarAsync(cancellationToken) ?? 0)
            == 1;
    }

    private static string QuoteIdentifier(string value) =>
        "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";

    private static string EscapeLiteral(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);
}
