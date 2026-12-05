Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-DatabaseName {
    param(
        [Parameter(Mandatory)]
        [string] $DatabaseName,

        [switch] $Testing
    )

    if ($DatabaseName -notmatch '^[A-Za-z][A-Za-z0-9_]{0,127}$') {
        throw 'DatabaseName contains invalid characters.'
    }

    if ($Testing -and
        -not $DatabaseName.StartsWith(
            'DiveCenterManager_Test_',
            [StringComparison]::Ordinal)) {
        throw 'Testing database names must start with DiveCenterManager_Test_.'
    }
}

function Assert-DestructiveTarget {
    param(
        [Parameter(Mandatory)]
        [string] $DatabaseName,

        [Parameter(Mandatory)]
        [string] $ConfirmDatabaseName,

        [switch] $AllowProtectedDatabase
    )

    if ($ConfirmDatabaseName -cne $DatabaseName) {
        throw 'ConfirmDatabaseName must exactly match DatabaseName.'
    }

    $protectedNames = @(
        'master',
        'model',
        'msdb',
        'tempdb',
        'DiveCenterDb',
        'DiveMarketplaceDb'
    )

    if ($protectedNames -ccontains $DatabaseName -and
        -not $AllowProtectedDatabase) {
        throw "Protected database target refused: $DatabaseName."
    }
}

function Invoke-DatabaseTool {
    param(
        [Parameter(Mandatory)]
        [string] $Command,

        [Parameter(Mandatory)]
        [string] $ServerInstance,

        [Parameter(Mandatory)]
        [string] $DatabaseName,

        [string[]] $AdditionalArguments = @(),

        [switch] $Testing,

        [string] $ConnectionStringEnvironmentVariable =
            'DCM_DATABASE_ADMIN_CONNECTION'
    )

    Assert-DatabaseName -DatabaseName $DatabaseName -Testing:$Testing

    $connectionString =
        [Environment]::GetEnvironmentVariable(
            $ConnectionStringEnvironmentVariable,
            'Process')

    $temporaryEnvironmentVariable = 'DCM_DATABASE_TOOL_CONNECTION'

    if ([string]::IsNullOrWhiteSpace($connectionString)) {
        if ($Testing) {
            if ($ServerInstance -notin @(
                    '.\SQLEXPRESS',
                    '(local)\SQLEXPRESS',
                    'localhost\SQLEXPRESS')) {
                throw 'Testing is restricted to the local SQLEXPRESS instance.'
            }

            $connectionString =
                "Server=$ServerInstance;Database=master;" +
                'Integrated Security=True;Encrypt=False;' +
                'TrustServerCertificate=False;Connect Timeout=15;'
        }
        else {
            $connectionString =
                "Server=$ServerInstance;Database=master;" +
                'Integrated Security=True;Encrypt=True;' +
                'TrustServerCertificate=False;Connect Timeout=15;'
        }
    }

    [Environment]::SetEnvironmentVariable(
        $temporaryEnvironmentVariable,
        $connectionString,
        'Process')

    $toolProject = Join-Path $PSScriptRoot `
        'Tools\DiveCenterManager.DatabaseTools.csproj'

    $arguments = @(
        'run',
        '--project', $toolProject,
        '--configuration', 'Release',
        '--no-launch-profile',
        '--',
        $Command,
        '--connection-env', $temporaryEnvironmentVariable,
        '--database', $DatabaseName
    )

    if ($Testing) {
        $arguments += '--testing'
    }

    $arguments += $AdditionalArguments

    try {
        & dotnet @arguments

        if ($LASTEXITCODE -ne 0) {
            throw "Database tool failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        [Environment]::SetEnvironmentVariable(
            $temporaryEnvironmentVariable,
            $null,
            'Process')
    }
}
