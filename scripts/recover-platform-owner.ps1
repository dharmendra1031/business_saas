param(
    [Parameter(Mandatory = $true)][string]$Email,
    [Parameter(Mandatory = $true)][string]$Reason,
    [Parameter(Mandatory = $true)][string]$ApiDll
)
$ErrorActionPreference = 'Stop'
if ((Read-Host 'Confirm all API instances stopped, verified backup and approved incident (type RECOVER)') -cne 'RECOVER') {
    throw 'Recovery cancelled.'
}
if (-not (Test-Path -LiteralPath $ApiDll -PathType Leaf)) { throw 'Published API binary not found.' }
$securePassword = Read-Host 'New dedicated Super Admin password (16–128 characters)' -AsSecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
try {
    $env:PLATFORM_RECOVERY_EMAIL = $Email
    $env:PLATFORM_RECOVERY_REASON = $Reason
    $env:PLATFORM_RECOVERY_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
    dotnet $ApiDll --recover-platform-owner
    if ($LASTEXITCODE -ne 0) { throw 'Platform owner recovery failed.' }
}
finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    Remove-Item Env:PLATFORM_RECOVERY_PASSWORD, Env:PLATFORM_RECOVERY_EMAIL, Env:PLATFORM_RECOVERY_REASON -ErrorAction SilentlyContinue
}
