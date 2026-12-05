[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $DatabaseName,

    [string] $ServerInstance = '(local)\SQLEXPRESS',

    [switch] $Testing,

    [string] $ConnectionStringEnvironmentVariable =
        'DCM_DATABASE_ADMIN_CONNECTION'
)

. (Join-Path $PSScriptRoot 'DatabaseTools.ps1')

Invoke-DatabaseTool `
    -Command 'install' `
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
