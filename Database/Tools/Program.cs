using DiveCenterManager.DatabaseTools;

var arguments = args
    .Select((value, index) => (value, index))
    .Where(item => item.value.StartsWith("--", StringComparison.Ordinal))
    .ToDictionary(
        item => item.value[2..],
        item => item.index + 1 < args.Length &&
                !args[item.index + 1].StartsWith("--", StringComparison.Ordinal)
            ? args[item.index + 1]
            : "true",
        StringComparer.OrdinalIgnoreCase);

if (args.Length == 0)
{
    throw new InvalidOperationException("A database command is required.");
}

var commandName = args[0].ToLowerInvariant();
var connectionString = GetConnectionString();
var testing = arguments.ContainsKey("testing");
var manager = new DatabaseManager(connectionString, testing);
var databaseName = GetRequired("database");

switch (commandName)
{
    case "install":
        await manager.InstallAsync(databaseName, GetRequired("scripts"));
        if (arguments.TryGetValue("verify-script", out var verifyScript) &&
            !string.IsNullOrWhiteSpace(verifyScript) &&
            verifyScript != "true")
        {
            await manager.VerifyAsync(databaseName, verifyScript);
        }
        break;
    case "verify":
        await manager.VerifyAsync(databaseName, GetRequired("script"));
        break;
    case "backup":
        var backupPath = arguments.GetValueOrDefault("path");
        Console.WriteLine(await manager.BackupAsync(databaseName, backupPath));
        break;
    case "restore":
        await manager.RestoreAsync(
            databaseName,
            GetRequired("path"),
            arguments.ContainsKey("replace"));
        break;
    case "reset":
        await manager.DropDatabaseAsync(databaseName);
        await manager.InstallAsync(databaseName, GetRequired("scripts"));
        break;
    case "drop":
        await manager.DropDatabaseAsync(databaseName);
        break;
    default:
        throw new InvalidOperationException(
            $"Unknown database command: {commandName}.");
}

string GetRequired(string name)
{
    if (!arguments.TryGetValue(name, out var value) ||
        string.IsNullOrWhiteSpace(value) ||
        value == "true")
    {
        throw new InvalidOperationException(
            $"Missing required argument: --{name}.");
    }

    return value;
}

string GetConnectionString()
{
    if (arguments.TryGetValue("connection-file", out var connectionFile) &&
        !string.IsNullOrWhiteSpace(connectionFile) &&
        connectionFile != "true")
    {
        return File.ReadAllText(connectionFile).Trim();
    }

    var environmentVariable = GetRequired("connection-env");

    return Environment.GetEnvironmentVariable(environmentVariable)
        ?? throw new InvalidOperationException(
            $"Connection environment variable is not set: {environmentVariable}.");
}
