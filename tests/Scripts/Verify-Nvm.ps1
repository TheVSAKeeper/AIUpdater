$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\..\src\AIUpdater\Scripts\Update-Codex.ps1')
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('aiupdater-nvm-' + [guid]::NewGuid().ToString('N'))
$shim = Join-Path $fixture '.shim'
$prefix = Join-Path $fixture 'installs\v22.23.4'
$module = Join-Path $prefix 'node_modules\@opencode\cli'
$script:messages = [Collections.Generic.List[string]]::new()
$script:mutations = [Collections.Generic.List[string]]::new()
$script:config = 'false'
$script:toolVersion = '2.4.1'
$script:npmPrefix = $prefix
$script:commandsRoot = $shim
$script:nodeVersion = '22.23.4'
$next = Join-Path $fixture 'installs\v22.23.5'
$script:brokenAfterSwitch = $false
$script:pinned = $false
$script:badInventory = $false
$script:untrustedNode = $false
$script:conflict = $false
$script:reads = [Collections.Generic.List[string]]::new()
function Write-Log { param($Message) $script:messages.Add($Message) }
function Get-AuthenticodeSignature
{
    param($LiteralPath, $ErrorAction)
    $subject = if ($script:untrustedNode -and $LiteralPath -like '*\node.exe') { 'Other' } else { 'Fixture' }
    return [pscustomobject]@{Status='Valid';SignerCertificate=[pscustomobject]@{Subject=$subject}}
}
function Get-Command
{
    param($Name, $ErrorAction, [switch]$All)
    $base = if ($Name -eq 'nvm') { $fixture } elseif ($Name -eq 'npm') { $script:commandsRoot } else { $shim }
    return [pscustomobject]@{ Source = Join-Path $base "$Name.exe" }
}
function Invoke-CommandCapture
{
    param($FilePath, $Arguments, [switch]$NoLogCommand)
    $text = "$FilePath $($Arguments -join ' ')"
    $script:reads.Add($text)
    $output = switch ($text)
    {
        'nvm config get auto_install' { $script:config }
        'nvm default' { if ($script:pinned) { 'Default  : v22.15.0' } else { "Default  : v$script:nodeVersion" } }
        'node --version' { "v$script:nodeVersion" }
        'npm prefix -g' { $script:npmPrefix }
        'opencode --version' { "opencode v$script:toolVersion" }
        "npm --prefix $script:prefix list -g --depth=0 --json --silent" {
            if ($script:badInventory) { return [pscustomobject]@{ ExitCode=0; Text='{}' } }
            if ($script:conflict) { '{"dependencies":{"@opencode/cli":{"version":"2.4.1"},"opencode-ai":{"version":"1.0.0"}}}' }
            else { '{"dependencies":{"npm":{"version":"10.0.0"},"corepack":{"version":"0.32.0"},"@opencode/cli":{"version":"2.4.1"}}}' }
        }
        "npm --prefix $script:next list -g --depth=0 --json --silent" {
            if ($script:brokenAfterSwitch) { '{"dependencies":{"npm":{"version":"10.1.0"}}}' }
            else { '{"dependencies":{"@opencode/cli":{"version":"2.4.1"}}}' }
        }
        default { throw "Unexpected command: $text" }
    }
    return [pscustomobject]@{ExitCode=0;Text=$output}
}
function Get-NpmLatestVersion
{
    param($PackageName, $InstalledVersion, $NpmOptions)
    if ($PackageName -ne '@opencode/cli' -or ($NpmOptions -join ' ') -ne "--prefix $prefix") { throw 'Wrong version lookup' }
    return '2.5.1'
}
function Invoke-LoggedCommand
{
    param($FilePath, $Arguments)
    $script:mutations.Add("$FilePath $($Arguments -join ' ')")
    if ($FilePath -eq 'nvm' -and $Arguments[0] -eq 'use')
    {
        $script:nodeVersion = $Arguments[1]
        $script:npmPrefix = Join-Path $fixture "installs\v$script:nodeVersion"
    }
}
function Get-NodeLatestVersion { return '22.23.5' }
function Assert-NodeProtected
{
    param([string]$Expected)
    $script:messages.Clear()
    Invoke-CheckStage 'Node.js LTS'
    $json = @($script:messages | Where-Object { $_.StartsWith('UI_RESULT ') })
    $result = $json[0].Substring(10) | ConvertFrom-Json
    if (-not $result.ReadOnly -or $result.Installed -ne '22.23.4' -or $result.Info -notmatch $Expected)
    {
        throw "Missing NVM warning: $json"
    }
    $errorText = ''
    try { Update-DevelopmentTool 'Node.js LTS' } catch { $errorText = $_.Exception.Message }
    if ($errorText -notmatch $Expected -or $script:mutations.Count) { throw "Unsafe NVM change: $errorText $script:mutations" }
}
function Read-OpenCodeCheck
{
    $script:messages.Clear()
    $script:reads.Clear()
    Invoke-CheckStage 'OpenCode CLI'
    $row = @($script:messages | Where-Object { $_.StartsWith('UI_RESULT ') })
    if ($row.Count -ne 1) { throw 'Missing OpenCode result' }
    return $row[0].Substring(10) | ConvertFrom-Json
}
function Assert-OpenCodeProtected
{
    $check = Read-OpenCodeCheck
    if ($check.Result -notin @('UNKNOWN','ERROR') -or -not $check.ReadOnly -or -not $check.Info) { throw 'Ambiguous NVM ownership not reported' }
    $blocked = $false
    try { Invoke-StageUpdate 'OpenCode CLI' } catch { $blocked = $true }
    if (-not $blocked -or $script:mutations.Count) { throw 'Ambiguous NVM shim modified npm' }
}
try
{
    $null = New-Item -ItemType Directory -Path $shim,(Join-Path $module 'bin') -Force
    foreach ($path in @("$fixture\proxy.exe","$shim\opencode.exe","$shim\npm.exe","$shim\node.exe","$module\bin\opencode.exe","$prefix\opencode.cmd"))
    {
        Set-Content -LiteralPath $path -Value 'test proxy' -Encoding ASCII
    }
    $manifest = '{"name":"@opencode/cli","version":"2.4.1","bin":{"opencode":"./bin/opencode.exe"}}'
    Set-Content -LiteralPath "$module\package.json" -Value $manifest -Encoding ASCII
    Assert-NodeProtected '@opencode/cli@2.4.1'
    $script:pinned = $true
    Assert-NodeProtected 'NVM'
    $script:pinned = $false
    $script:untrustedNode = $true
    Assert-NodeProtected 'NVM'
    $script:untrustedNode = $false
    $script:badInventory = $true
    Assert-NodeProtected 'npm'
    $script:badInventory = $false
    Set-Content -LiteralPath "$shim\node.exe" -Value 'separate node shim' -Encoding ASCII
    $dest = Join-Path $next 'node_modules\@opencode\cli'
    $null = New-Item -ItemType Directory -Path "$dest\bin" -Force
    Set-Content -LiteralPath "$next\node.exe" -Value 'test node' -Encoding ASCII
    Set-Content -LiteralPath "$dest\package.json" -Value $manifest.Replace('2.4.1','2.3.8') -Encoding ASCII
    Assert-NodeProtected '@opencode/cli@2.4.1'
    Set-Content -LiteralPath "$dest\package.json" -Value $manifest -Encoding ASCII
    Set-Content -LiteralPath "$dest\bin\opencode.exe" -Value 'test' -Encoding ASCII
    Assert-NodeProtected '@opencode/cli@2.4.1'
    Set-Content -LiteralPath "$next\opencode.cmd" -Value 'test' -Encoding ASCII
    $script:brokenAfterSwitch = $true
    $errorText = ''
    try { Update-DevelopmentTool 'Node.js LTS' } catch { $errorText = $_.Exception.Message }
    if ($errorText -notmatch '22.23.4' -or ($script:mutations -join '|') -ne 'nvm use 22.23.5|nvm use 22.23.4' -or $script:nodeVersion -ne '22.23.4')
    {
        throw "Missing NVM rollback: $errorText $script:mutations"
    }
    $script:mutations.Clear()
    $script:brokenAfterSwitch = $false
    Update-DevelopmentTool 'Node.js LTS'
    if (($script:mutations -join '|') -ne 'nvm use 22.23.5') { throw 'Existing NVM runtime was reinstalled' }
    $script:mutations.Clear()
    $script:nodeVersion = '22.23.4'
    $script:npmPrefix = $prefix
    Write-Output 'PASS: NVM preflight, project pin, invalid inventory, missing or different globals, rollback and verified switch'
    $check = Read-OpenCodeCheck
    if ($check.Result -ne 'AVAILABLE' -or $check.Installed -ne '2.4.1' -or $check.Available -ne '2.5.1' -or $check.ReadOnly -or $script:mutations.Count)
    {
        throw "NVM OpenCode was not recognized: $($check | ConvertTo-Json -Compress)"
    }
    Invoke-StageUpdate 'OpenCode CLI'
    Invoke-ComponentAction 'OpenCode CLI' 'Uninstall'
    if (($script:mutations -join '|') -ne "npm --prefix $prefix install -g @opencode/cli@2.5.1|npm --prefix $prefix uninstall -g @opencode/cli")
    {
        throw 'NVM action targeted another prefix'
    }
    $script:mutations.Clear()
    $script:config = 'true'
    Assert-OpenCodeProtected
    if (@($script:reads | Where-Object { $_ -ne 'nvm config get auto_install' }).Count) { throw 'Auto-install guard ran a shim' }
    $script:config = 'false'
    $script:npmPrefix = Join-Path $fixture 'installs\v24.22.2'
    Assert-OpenCodeProtected
    $script:npmPrefix = $prefix
    $script:commandsRoot = Join-Path $fixture 'other-npm'
    Assert-OpenCodeProtected
    $script:commandsRoot = $shim
    $script:conflict = $true
    Assert-OpenCodeProtected
    $script:conflict = $false
    $script:toolVersion = '2.4.0'
    Assert-OpenCodeProtected
    $script:toolVersion = '2.4.1'
    Set-Content -LiteralPath "$module\package.json" -Value ($manifest.Replace('./bin/opencode.exe','../bin/opencode.exe')) -Encoding ASCII
    Assert-OpenCodeProtected
    Set-Content -LiteralPath "$module\package.json" -Value $manifest -Encoding ASCII
    Set-Content -LiteralPath "$shim\opencode.exe" -Value 'unrelated binary' -Encoding ASCII
    Assert-OpenCodeProtected
    Write-Output 'PASS: NVM proxy, active prefix, conflict, version, bin ownership, mutation guards and auto-install protection'
}
finally
{
    if ((Test-Path -LiteralPath $fixture) -and (Resolve-Path -LiteralPath $fixture).ProviderPath -eq $fixture -and
        (Split-Path -Parent $fixture) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and (Split-Path -Leaf $fixture) -match '^aiupdater-nvm-[0-9a-f]{32}$')
    {
        Remove-Item -LiteralPath $fixture -Recurse -Force
    }
}
