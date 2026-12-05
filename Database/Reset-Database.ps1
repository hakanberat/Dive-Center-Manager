[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory)]
    [string] $DatabaseName,

    [Parameter(Mandatory)]
    [string] $ConfirmDatabaseName,

    [string] $ServerInstance = '(local)\SQLEXPRESS',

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

if (-not $PSCmdlet.ShouldProcess(
        $DatabaseName,
        'Drop, recreate, migrate and verify database')) {
    return
}

Invoke-DatabaseTool `
    -Command 'reset' `
    -ServerInstance $ServerInstance `
    -DatabaseName $DatabaseName `
    -Testing:$Testing `
    -ConnectionStringEnvironmentVariable $ConnectionStringEnvironmentVariable `
    -AdditionalArguments @('--scripts', $PSScriptRoot)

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
