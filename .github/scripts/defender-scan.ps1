# Scans files with Microsoft Defender on a GitHub runner and fails if anything is found.
# The runner excludes all drives and turns real-time protection off; -DisableRemediation ignores the exclusions.
param([Parameter(Mandatory)][string[]]$Path)
$ErrorActionPreference = 'Stop'

$tool = Get-ChildItem "$env:ProgramData\Microsoft\Windows Defender\Platform\*\MpCmdRun.exe" -ErrorAction SilentlyContinue |
    Where-Object { $_.Directory.Name -match '^\d+(\.\d+){3}-' } |
    Sort-Object { [version]($_.Directory.Name -replace '-.*') } | Select-Object -Last 1 -ExpandProperty FullName
if (-not $tool) { $tool = "$env:ProgramFiles\Windows Defender\MpCmdRun.exe" }

if ((Get-Service WinDefend).Status -ne 'Running') { Start-Service WinDefend }
# The runner may be updating Defender itself at the same time, which restarts the service. So technical errors are retried.
$attempts = 6
for ($i = 1; $i -le $attempts; $i++) {
    & $tool -SignatureUpdate -MMPC | Out-Host
    if ($LASTEXITCODE -eq 0) { break }
    Write-Warning "The signatures could not be updated (attempt $i)"
    Start-Sleep 20
}
$status = Get-MpComputerStatus
"Signatures $($status.AntivirusSignatureVersion) from $($status.AntivirusSignatureLastUpdated)"
if ($status.AntivirusSignatureLastUpdated -lt (Get-Date).AddDays(-7)) { throw 'The Defender signatures are too old' }

function Invoke-Scan([string]$Target) {
    for ($i = 1; $i -le $attempts; $i++) {
        $output = & $tool -Scan -ScanType 3 -File $Target -DisableRemediation | Out-String
        $code = $LASTEXITCODE
        # A threat has the same exit code 2 but not this message; it is never retried.
        if ($code -eq 0 -or $output -notmatch 'Failed with hr') { break }
        Write-Warning "The scan did not run (attempt $i):`n$output"
        Start-Sleep 20
    }
    [pscustomobject]@{ Code = $code; Output = $output }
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
