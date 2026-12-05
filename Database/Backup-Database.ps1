[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $DatabaseName,

    [string] $ServerInstance = '(local)\SQLEXPRESS',

    [string] $BackupPath,

    [switch] $Testing,

    [string] $ConnectionStringEnvironmentVariable =
        'DCM_DATABASE_ADMIN_CONNECTION'
)

. (Join-Path $PSScriptRoot 'DatabaseTools.ps1')

$additionalArguments = @()

if (-not [string]::IsNullOrWhiteSpace($BackupPath)) {
    $resolvedParent = Resolve-Path `
        -LiteralPath (Split-Path -Parent $BackupPath) `
        -ErrorAction Stop
    $BackupPath = Join-Path $resolvedParent.Path `
        (Split-Path -Leaf $BackupPath)
    $additionalArguments += @('--path', $BackupPath)
}

Invoke-DatabaseTool `
    -Command 'backup' `
    -ServerInstance $ServerInstance `
    -DatabaseName $DatabaseName `
    -Testing:$Testing `
    -ConnectionStringEnvironmentVariable $ConnectionStringEnvironmentVariable `
    -AdditionalArguments $additionalArguments
