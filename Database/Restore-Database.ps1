[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory)]
    [string] $DatabaseName,

    [Parameter(Mandatory)]
    [string] $ConfirmDatabaseName,

    [Parameter(Mandatory)]
    [string] $BackupPath,

    [string] $ServerInstance = '(local)\SQLEXPRESS',

    [switch] $ReplaceExisting,

    [switch] $AllowProtectedDatabase,

    [switch] $Testing,

    [string] $ConnectionStringEnvironmentVariable =
        'DCM_DATABASE_ADMIN_CONNECTION'
)

. (Join-Path $PSScriptRoot 'DatabaseTools.ps1')

Assert-DatabaseName -DatabaseName $DatabaseName -Testing:$Testing
Assert-DestructiveTarget `
    -DatabaseName $DatabaseName `
    -ConfirmDatabaseName $ConfirmDatabaseName `
    -AllowProtectedDatabase:$AllowProtectedDatabase

$BackupPath = (Resolve-Path -LiteralPath $BackupPath -ErrorAction Stop).Path

if (-not $PSCmdlet.ShouldProcess(
        $DatabaseName,
        "Restore database from $BackupPath")) {
    return
}

$additionalArguments = @('--path', $BackupPath)

if ($ReplaceExisting) {
    $additionalArguments += '--replace'
}

Invoke-DatabaseTool `
    -Command 'restore' `
    -ServerInstance $ServerInstance `
    -DatabaseName $DatabaseName `
    -Testing:$Testing `
    -ConnectionStringEnvironmentVariable $ConnectionStringEnvironmentVariable `
    -AdditionalArguments $additionalArguments

Invoke-DatabaseTool `
    -Command 'verify' `
    -ServerInstance $ServerInstance `
    -DatabaseName $DatabaseName `
    -Testing:$Testing `
    -ConnectionStringEnvironmentVariable $ConnectionStringEnvironmentVariable `
    -AdditionalArguments @(
        '--script',
        (Join-Path $PSScriptRoot 'VerifyDatabase.sql')
    )
