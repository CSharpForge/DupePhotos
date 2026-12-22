<#
.SYNOPSIS
  Packs the Release build into an MSIX package for the Microsoft Store.

.DESCRIPTION
  Copies the build output and the Store logos into a staging folder, writes
  AppxManifest.xml from AppxManifest.template.xml, and runs MakeAppx.exe from the
  Windows SDK. The package is left unsigned: the Store signs MSIX packages itself.

.EXAMPLE
  ./store/Build-StorePackage.ps1 -BuildOutput artifacts/store/win-x64 -Version 1.2.3.0 `
    -IdentityName 12345Contoso.MyApp -Publisher "CN=..." `
    -PublisherDisplayName "Contoso" -DisplayName "My App"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $BuildOutput,
    [Parameter(Mandatory)] [string] $Version,
    [string] $IdentityName,
    [string] $Publisher,
    [string] $PublisherDisplayName,
    [string] $DisplayName,
    [ValidateSet('x64', 'x86', 'arm64', 'neutral')] [string] $Arch = 'x64',
    [string] $OutFile = 'store-out/DupePhotos.msix'
)

$ErrorActionPreference = 'Stop'

foreach ($name in 'IdentityName', 'Publisher', 'PublisherDisplayName', 'DisplayName') {
    if ([string]::IsNullOrWhiteSpace((Get-Variable $name -ValueOnly))) {
        throw "$name is empty. Set the matching STORE_* repository variable (see the README)."
    }
}

# The Store needs four numeric parts, and the last one must be 0.
if ($Version -notmatch '^\d+\.\d+\.\d+\.0$') {
    throw "Version '$Version' must look like 1.2.3.0 (the last part must be 0 for the Store)."
}

$storeDir = $PSScriptRoot
$staging  = Join-Path ([IO.Path]::GetTempPath()) ("msix-" + [Guid]::NewGuid())
New-Item -ItemType Directory -Path $staging | Out-Null

try {
    # App files (no debug symbols or XML docs).
    Copy-Item -Path (Join-Path $BuildOutput '*') -Destination $staging -Recurse `
        -Exclude '*.pdb', '*.xml', '*.vshost.*'
    Copy-Item -Path (Join-Path $storeDir 'Assets') -Destination $staging -Recurse

    function ConvertTo-XmlText([string] $s) { [Security.SecurityElement]::Escape($s) }

    $manifest = Get-Content -Raw (Join-Path $storeDir 'AppxManifest.template.xml')
    $values = [ordered]@{
        '{{IDENTITY_NAME}}'          = ConvertTo-XmlText $IdentityName
        '{{PUBLISHER}}'              = ConvertTo-XmlText $Publisher
        '{{PUBLISHER_DISPLAY_NAME}}' = ConvertTo-XmlText $PublisherDisplayName
        '{{DISPLAY_NAME}}'           = ConvertTo-XmlText $DisplayName
        '{{VERSION}}'                = $Version
        '{{ARCH}}'                   = $Arch
    }
    foreach ($key in $values.Keys) { $manifest = $manifest.Replace($key, $values[$key]) }
    if ($manifest -match '\{\{[A-Z_]+\}\}') { throw "Unfilled value in manifest: $($Matches[0])" }
    [xml] $manifest | Out-Null   # fails here if the XML is broken
    Set-Content -Path (Join-Path $staging 'AppxManifest.xml') -Value $manifest -Encoding UTF8

    # Newest MakeAppx.exe from the Windows SDK (preinstalled on GitHub's windows runners).
    $makeAppx = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
        Where-Object { $_.Directory.Parent.Name -match '^\d+(\.\d+){3}$' } |
        Sort-Object { [version] $_.Directory.Parent.Name } -Descending |
        Select-Object -First 1
    if (-not $makeAppx) { throw 'MakeAppx.exe not found. Install the Windows 10/11 SDK.' }

    $outPath = [IO.Path]::GetFullPath($OutFile)
    New-Item -ItemType Directory -Path (Split-Path $outPath) -Force | Out-Null
    & $makeAppx.FullName pack /d $staging /p $outPath /o /h SHA256
    if ($LASTEXITCODE -ne 0) { throw "MakeAppx failed with exit code $LASTEXITCODE" }

    Write-Host "Created $outPath"
    if ($env:GITHUB_OUTPUT) { "msix=$outPath" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8 }
}
finally {
    Remove-Item -Recurse -Force $staging -ErrorAction SilentlyContinue
}
