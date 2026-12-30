# Collects the licences of everything that is shipped. Called by build.ps1 after publishing.
#   artifacts\license-LANGUAGE.txt              shown by the installer, must be accepted
#   artifacts\publish\ARCH\LICENSE.txt etc.     installed next to the programs
param([Parameter(Mandatory)][string]$Publish, [string[]]$Architectures = @('x64', 'x86', 'arm64'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$rule = '=' * 80

function Read-Text([string]$Path) { ([IO.File]::ReadAllText($Path) -replace "`r?`n", "`r`n").Trim("`r", "`n") }
function Write-Text([string]$Path, [string]$Text) { [IO.File]::WriteAllText($Path, $Text + "`r`n", (New-Object Text.UTF8Encoding $true)) }

$licence = Read-Text "$root\LICENSE"

# The installer wraps the lines itself, so its page needs one line per paragraph. The heading keeps its lines.
$paragraphs = ($licence -replace '(?s)\s*END OF TERMS AND CONDITIONS.*', '') -split '(?:\r\n[ \t]*){2,}'
$licencePage = (@(($paragraphs[0] -replace '(?m)^[ \t]+', '').Trim()) +
    @($paragraphs | Select-Object -Skip 1 | ForEach-Object { ($_ -replace '\s+', ' ').Trim() })) -join "`r`n`r`n"
$packages = [ordered]@{}
$folder = $null
foreach ($project in 'App', 'Service') {
    $assets = Get-Content "$root\src\NutClient.$project\obj\project.assets.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    $folder = @($assets.packageFolders.PSObject.Properties.Name)[0]
    foreach ($library in $assets.libraries.PSObject.Properties) {
        # Build tools are not shipped.
        if ($library.Value.type -eq 'package' -and $library.Name -notmatch '^Microsoft\.(NET\.ILLink|Windows\.SDK\.BuildTools)') {
            $packages[$library.Name] = Join-Path $folder $library.Value.path
        }
    }
}
$runtime = (Get-Content "$Publish\$($Architectures[0])\NutClient.Service.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks[0].version
$packages[".NET runtime/$runtime"] = Join-Path $folder "microsoft.netcore.app.runtime.win-$($Architectures[0])\$runtime"

# Several packages carry the same text; print it once.
$texts = [ordered]@{}
foreach ($name in $packages.Keys) {
    $files = @(Get-ChildItem $packages[$name] -File | Where-Object { $_.Name -match '^(licen[sc]e|notice|third-?party-?notices)\.(txt|md)$' })
    if (-not $files) { throw "No licence text found for $name" }
    foreach ($file in $files) {
        $text = Read-Text $file.FullName
        if (-not $texts.Contains($text)) { $texts[$text] = New-Object Collections.Generic.List[string] }
        $texts[$text].Add($name)
    }
}
$notices = "NUT Client contains the following third-party components.`r`n" +
    "The Windows API projections (Microsoft.Windows.SDK.NET, WinRT.Runtime) are part of the Windows SDK: https://aka.ms/WinSDKLicenseURL"
foreach ($text in $texts.Keys) { $notices += "`r`n`r`n$rule`r`n$($texts[$text] -join "`r`n")`r`n$rule`r`n`r`n$text" }

foreach ($arch in $Architectures) {
    Write-Text "$Publish\$arch\LICENSE.txt" $licence
    Write-Text "$Publish\$arch\NOTICE.txt" (Read-Text "$root\NOTICE")
    Write-Text "$Publish\$arch\THIRD-PARTY-NOTICES.txt" $notices
}

# The Windows App SDK may only be passed on to users who agree to its terms.
$microsoft = @($packages.Keys | Where-Object { $_ -like 'Microsoft.WindowsAppSDK.WinUI/*' })[0]
$terms = Read-Text (Join-Path $packages[$microsoft] 'license.txt')
foreach ($intro in Get-ChildItem "$PSScriptRoot\license-intro.*.txt") {
    $language = $intro.Name.Split('.')[1]
    Write-Text "$root\artifacts\license-$language.txt" ((Read-Text $intro.FullName) +
        "`r`n`r`nPART 1: NUT CLIENT`r`n`r`n$licencePage" +
        "`r`n`r`nPART 2: MICROSOFT COMPONENTS`r`n`r`n$($terms -replace '(?m)^_+\r?\n?', '')")
}
