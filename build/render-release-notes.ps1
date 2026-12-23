#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Version,
    [string]$Head = 'HEAD',
    [string]$RepoSlug = 'TheVSAKeeper/AIUpdater',
    [string]$RepoUrl = "https://github.com/$RepoSlug",
    [string]$Dist,
    [switch]$Online
)
$ErrorActionPreference = 'Stop'
if ($RepoUrl.TrimEnd('/') -cne "https://github.com/$RepoSlug") { throw 'Адрес и имя репозитория не совпадают.' }
$root = Split-Path $PSScriptRoot -Parent
$info = @{}
if ($PSBoundParameters.ContainsKey('Version')) { $info.Version = $Version }
$release = & "$PSScriptRoot/release-info.ps1" @info
$lock = Get-Content "$PSScriptRoot/../src/AIUpdater/packages.lock.json" -Raw | ConvertFrom-Json -AsHashtable
$tool = @($lock.dependencies.Values | ForEach-Object { $_['KeepShell.ReleaseNotes'] })[0]
if ($tool.resolved -notmatch '^\d+\.\d+\.\d+$') { throw 'Missing release tool version.' }
$archive = "$PSScriptRoot/../packages/KeepShell.ReleaseNotes.$($tool.resolved).nupkg"
$stream = [IO.File]::OpenRead($archive)
try {
  $hash = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($stream))
  if ($hash -cne $tool.contentHash) { throw 'Release tool hash mismatch.' }
  $stream.Position = 0
  $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
  try {
    $module = $zip.GetEntry('tools/KeepShell.ReleaseNotes.psm1')
    $temp = [IO.Directory]::CreateTempSubdirectory('release-notes-')
    try {
      $path = Join-Path $temp.FullName 'KeepShell.ReleaseNotes.psm1'
      [IO.Compression.ZipFileExtensions]::ExtractToFile($module, $path)
      Import-Module $path -Force -Scope Local
    } finally { $temp.Delete($true) }
  } finally { $zip.Dispose() }
} finally { $stream.Dispose() }

$range = @{ IncludeIntermediate = $true }
if ($Online -or (Test-Path -LiteralPath "$root/.git")) {
    $range = Get-ReleaseRange -Root $root -Version $release.Version -Repository $RepoSlug -Head $Head -Online:$Online
}
$assets = if ($Dist) {
    Get-ChildItem -LiteralPath $Dist -File -Name
} else {
    "AIUpdater-$($release.Tag)-win-x64.zip"
    "AIUpdater-$($release.Tag)-win-x64-portable.zip"
}
$downloads = Get-Content "$root/.github/release-body.md" -Raw
New-ReleaseBody -Repository $RepoSlug -Version $release.Version -Downloads $downloads -Assets $assets -Journals @{ru="$root/CHANGELOG.md"} @range
