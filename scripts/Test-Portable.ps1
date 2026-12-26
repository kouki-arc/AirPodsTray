[CmdletBinding()]
param(
    [string]$Path = (Join-Path $PSScriptRoot '../app/publish'),
    [string]$ExpectedVersion
)

$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath $Path).FullName.TrimEnd('\', '/')
$expected = @(
    'AirPodsTray.exe'
    'LICENSE'
    'licenses/dotnet-LICENSE.txt'
    'licenses/dotnet-THIRD-PARTY-NOTICES.txt'
    'licenses/windowsdesktop-LICENSE.txt'
    'licenses/third-party.md'
)

$files = @(Get-ChildItem -LiteralPath $root -Force -File -Recurse)
$actual = @($files | ForEach-Object {
    if ($_.Length -eq 0) { throw "Empty file: $($_.Name)" }
    $_.FullName.Substring($root.Length + 1).Replace('\', '/')
})
$diff = Compare-Object -ReferenceObject $expected -DifferenceObject $actual -CaseSensitive
if ($diff) {
    throw "Unexpected or missing release files: $($diff.InputObject -join ', ')"
}

function Assert-SameFile([string]$Source, [string]$Published) {
    $origin = Get-FileHash -LiteralPath (Join-Path $PSScriptRoot "../$Source")
    $copy = Get-FileHash -LiteralPath (Join-Path $root $Published)
    if ($origin.Hash -ne $copy.Hash) { throw "Outdated release file: $Published" }
}

Assert-SameFile 'LICENSE' 'LICENSE'
Assert-SameFile 'docs/third-party.md' 'licenses/third-party.md'

$exe = Get-Item -LiteralPath (Join-Path $root 'AirPodsTray.exe')
$version = $exe.VersionInfo.ProductVersion.Split('+')[0]
if ($ExpectedVersion -and $version -cne $ExpectedVersion) {
    throw "Version mismatch: $version vs $ExpectedVersion"
}
Write-Output "Verified AirPodsTray $version ($($files.Count) files)."

