# Scans files with Microsoft Defender on a GitHub runner and fails if anything is found.
# The runner excludes all drives and turns real-time protection off; -DisableRemediation ignores the exclusions.
param([Parameter(Mandatory)][string[]]$Path)
$ErrorActionPreference = 'Stop'

$tool = Get-ChildItem "$env:ProgramData\Microsoft\Windows Defender\Platform\*\MpCmdRun.exe" -ErrorAction SilentlyContinue |
    Where-Object { $_.Directory.Name -match '^\d+(\.\d+){3}-' } |
    Sort-Object { [version]($_.Directory.Name -replace '-.*') } | Select-Object -Last 1 -ExpandProperty FullName
if (-not $tool) { $tool = "$env:ProgramFiles\Windows Defender\MpCmdRun.exe" }

if ((Get-Service WinDefend).Status -ne 'Running') { Start-Service WinDefend }
& $tool -SignatureUpdate -MMPC | Out-Host
if ($LASTEXITCODE -ne 0) { Write-Warning 'The signatures could not be updated' }
$status = Get-MpComputerStatus
"Signatures $($status.AntivirusSignatureVersion) from $($status.AntivirusSignatureLastUpdated)"
if ($status.AntivirusSignatureLastUpdated -lt (Get-Date).AddDays(-7)) { throw 'The Defender signatures are too old' }

function Invoke-Scan([string]$Target) {
    $output = & $tool -Scan -ScanType 3 -File $Target -DisableRemediation | Out-String
    [pscustomobject]@{ Code = $LASTEXITCODE; Output = $output }
}

# Proves that the scan works: the harmless EICAR test file must be found. It is split here so that this script is not.
$probe = Join-Path $env:RUNNER_TEMP 'eicar.com'
[IO.File]::WriteAllText($probe, ('X5O!P%@AP[4\PZX54(P^)7CC)7}$' + 'EICAR-STANDARD-' + 'ANTIVIRUS-TEST-FILE!$H+H*'))
$result = Invoke-Scan $probe
Remove-Item $probe -Force -ErrorAction SilentlyContinue
if ($result.Code -ne 2 -or $result.Output -notmatch 'EICAR') { throw "Defender does not detect the test file:`n$($result.Output)" }
'Self-test passed: Defender detects the test file'

foreach ($target in $Path) {
    $target = (Resolve-Path $target).Path
    $result = Invoke-Scan $target
    $result.Output
    if ($result.Code -ne 0) { throw "Defender reported a threat or an error in $target (code $($result.Code))" }
    "Clean: $target"
}
