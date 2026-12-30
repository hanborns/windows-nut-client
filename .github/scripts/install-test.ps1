# Installs the last release on a GitHub runner, updates it to the new installer, checks the service and uninstalls it.
# No UPS is configured, so nothing can shut the runner down.
param([Parameter(Mandatory)][string]$Installer, [string]$Previous)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'This test installs and removes the program and is meant for GitHub runners only' }
$folder = "$env:ProgramFiles\NUT Client"
$config = "$env:ProgramData\NutClient\config.json"

function Invoke-Setup([string]$File) {
    $process = Start-Process $File '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw "$File failed with exit code $($process.ExitCode)" }
}
function Wait-For([string]$What, [scriptblock]$Condition) {
    foreach ($i in 1..60) {
        if (& $Condition) { "OK: $What"; return }
        Start-Sleep 1
    }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'NutClient' } -ErrorAction SilentlyContinue |
        Format-List TimeCreated, Id, Message | Out-Host
    throw "Timed out: $What"
}

if ($Previous) {
    Invoke-Setup $Previous
    Wait-For 'the previous version runs' { (Get-Service NutClient -ErrorAction SilentlyContinue).Status -eq 'Running' }
    Stop-Service NutClient
    [IO.File]::WriteAllText($config, '{"TestMode":true}')
}

$start = Get-Date
Invoke-Setup $Installer
Wait-For 'the service runs' { (Get-Service NutClient -ErrorAction SilentlyContinue).Status -eq 'Running' }
$expected = (Get-Item $Installer).VersionInfo.ProductVersion.Trim()
$installed = (Get-Item "$folder\NutClient.App.exe").VersionInfo.ProductVersion
if ($installed -notlike "$expected*") { throw "Version $installed is installed instead of $expected" }
"OK: version $installed"
Wait-For 'the start is in the Windows event log with ID 100' {
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'NutClient'; Id = 100; StartTime = $start } -ErrorAction SilentlyContinue |
        Where-Object { $_.Message -match 'The NUT Client service has started' }
}
if ($Previous) {
    if (-not (Get-Content $config -Raw | ConvertFrom-Json).TestMode) { throw 'The update lost the settings' }
    'OK: the settings survived the update'
}

Invoke-Setup "$folder\unins000.exe"
Wait-For 'the service is gone' { -not (Get-Service NutClient -ErrorAction SilentlyContinue) }
Wait-For 'the program is gone' { -not (Test-Path "$folder\NutClient.Service.exe") }
