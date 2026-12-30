# Runs the tests, publishes the app and the service for all architectures and builds artifacts\NutClient-VERSION-setup.exe.
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Invoke-Checked([string]$File, [string[]]$Arguments) {
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$File failed with exit code $LASTEXITCODE" }
}

[xml]$props = Get-Content Directory.Build.props
$version = $props.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
if (-not $SkipTests) { Invoke-Checked dotnet @('test', 'tests\NutClient.Tests') }

$publish = Join-Path $PSScriptRoot 'artifacts\publish'
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
foreach ($arch in 'x64', 'x86', 'arm64') {
    # Both programs share one folder and therefore one copy of the .NET runtime.
    $common = @('-c', 'Release', '-r', "win-$arch", '--self-contained', 'true', '-p:PublishReadyToRun=true',
        '-p:DebugType=none', '-o', "$publish\$arch", '--nologo', '-v', 'quiet')
    Invoke-Checked dotnet (@('publish', 'src\NutClient.Service') + $common)
    Invoke-Checked dotnet (@('publish', 'src\NutClient.App', "-p:Platform=$arch") + $common)
    foreach ($file in 'NutClient.Service.exe', 'NutClient.App.exe', 'NutClient.App.pri', 'Assets\app.ico') {
        if (-not (Test-Path "$publish\$arch\$file")) { throw "$arch is incomplete: $file is missing" }
    }
}

& "$PSScriptRoot\installer\licenses.ps1" -Publish $publish

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is missing: winget install JRSoftware.InnoSetup' }
Invoke-Checked $iscc @('/Qp', "/DAppVersion=$version", 'installer\NutClient.iss')
Get-Item "artifacts\NutClient-$version-setup.exe" | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB) } }
