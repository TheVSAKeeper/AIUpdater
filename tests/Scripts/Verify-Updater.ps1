$ErrorActionPreference = 'Stop'
$scriptsDirectory = Join-Path $PSScriptRoot '..\..\src\AIUpdater\Scripts'
. (Join-Path $scriptsDirectory 'Update-Codex.ps1')
$realInvokeCommandCapture = (Get-Item Function:\Invoke-CommandCapture).ScriptBlock
$realInvokeLoggedCommand = (Get-Item Function:\Invoke-LoggedCommand).ScriptBlock
$realStopCodexProcess = (Get-Item Function:\Stop-CodexProcess).ScriptBlock
$script:messages = [System.Collections.Generic.List[string]]::new()
$script:commands = [System.Collections.Generic.List[string]]::new()
function Write-Log
{
    param($Message) $script:messages.Add($Message)
}
function Test-Tool
{
    param($Name) return $true
}
function Invoke-LoggedCommand
{
    param($FilePath, $Arguments, $WorkingDirectory) $script:commands.Add("$FilePath $( $Arguments -join ' ' )")
}
function Invoke-CommandCapture
{
    param($FilePath, $Arguments, $WorkingDirectory, [switch]$NoLogCommand)
    if ($FilePath -eq 'claude')
    {
        return [pscustomobject]@{ ExitCode = 0; Text = '[{"id":"missing@market","scope":"project","projectPath":"C:\\AIUpdater-nonexistent-test-project"},{"id":"valid@market","scope":"user","version":"1"},{"id":"built-in@builtin","scope":"user"},{"id":"company@market","scope":"managed"},{"id":"other@market","scope":"local","projectPath":"."}]' }
    }
    return [pscustomobject]@{ ExitCode = $script:wingetExitCode; Text = 'mock winget result' }
}
$script:HadFailure = $false
$script:FailureCount = 0
Update-ClaudePlugins
if ($script:HadFailure)
{
    throw 'Missing project directory incorrectly fails the update'
}
if ($script:commands -match 'missing@market|@builtin|company@market|other@market')
{
    throw 'Attempted update of a bundled or managed plugin or in an invalid project'
}
if (-not ($script:commands -match 'valid@market'))
{
    throw 'Valid user plugin was not updated'
}
if (-not ($script:messages -match 'project directory no longer exists'))
{
    throw 'Missing project was not reported'
}
& {
    function Invoke-CommandCapture
    {
        param($FilePath, $Arguments, [switch]$NoLogCommand)
        if (-not $NoLogCommand -or $FilePath -ne 'codex') { throw 'Unexpected plugin dispatch' }
        $text = switch ($Arguments -join ' ')
        {
            'plugin marketplace upgrade --json' { '{"source":"fixture-private-field"}' }
            'plugin list --json' { '{"installed":[{"pluginId":"fixture-private-field"}]}' }
            default { throw 'Unexpected plugin command' }
        }
        return [pscustomobject]@{ ExitCode=$code; Text=$text }
    }
    $code = 0
    Update-CodexPlugins
    if ($script:messages -match 'fixture-private-field' -or -not ($script:messages -match 'Installed Codex plugin count: 1')) { throw 'Inventory details leaked' }
    $code = 1
    $blocked = $false
    try { Update-CodexPlugins } catch { $blocked = $true }
    if (-not $blocked) { throw 'Failed marketplace refresh was reported as success' }
}

$script:wingetExitCode = 0
Update-AntigravityDesktop
$script:wingetExitCode = -1978335189
function Invoke-CommandCapture
{
    param($FilePath, $Arguments)
    return [pscustomobject]@{
        ExitCode = $( if ($Arguments[0] -eq 'list')
        {
            0
        }
        else
        {
            $script:wingetExitCode
        } ); Text = 'mock'
    }
}
Update-AntigravityDesktop
if (-not ($script:messages -match 'already up to date'))
{
    throw 'No-update result was not accepted'
}
$script:wingetExitCode = 123
$failed = $false
try
{
    Update-AntigravityDesktop
}
catch
{
    $failed = $true
}
if (-not $failed)
{
    throw 'Installer error incorrectly accepted'
}

Invoke-UpdateStep -Name 'Antigravity CLI' -ScriptBlock { throw 'simulated failure' }
Invoke-UpdateStep -Name 'Claude Code' -ScriptBlock { }
if (-not ($script:messages -contains '=== FAILED: Antigravity CLI ==='))
{
    throw 'Missing failed stage result'
}
if (-not ($script:messages -contains '=== COMPLETED: Claude Code ==='))
{
    throw 'A previous error leaked into the next stage'
}
Write-Output 'PASS: missing project skip, valid plugin update, winget outcomes, independent stage results'

$script:commands.Clear()
$script:messages.Clear()
function Invoke-LoggedCommand
{
    throw 'Check-only mode attempted a modifying command'
}
function Stop-CodexProcess
{
    throw 'Check-only mode stopped Codex'
}
function Stop-ClaudeDesktopProcess
{
    throw 'Check-only mode stopped Claude'
}
function Start-CodexProcess
{
    throw 'Check-only mode restarted Codex'
}
function Write-AppxEvents
{
}
function Start-ClaudeDesktopProcess
{
    throw 'Check-only mode restarted Claude'
}
function Get-CodexVersion
{
    return [version]'1.0.0'
}
function Get-CodexPackagedStoreUpdateState
{
    return [pscustomobject]@{ Success = $true; Updates = @([pscustomobject]@{ Name = 'OpenAI.Codex'; Version = '2.0.0' }) }
}
$script:testScriptPath = $PSCommandPath
function Get-Command
{
    param($Name, $ErrorAction)
    if ($Name -eq 'node') { return [pscustomobject]@{ Source = 'C:\Program Files\nodejs\node.exe' } }
    if ($Name -eq 'opencode') { return $null }
    return [pscustomobject]@{ Source = $script:testScriptPath }
}
function Invoke-CommandCapture
{
    param($FilePath, $Arguments, $WorkingDirectory, [switch]$NoLogCommand)
    $script:commands.Add("$FilePath $( $Arguments -join ' ' )")
    if ($FilePath -eq 'dotnet' -and $Arguments[0] -eq '--list-sdks')
    {
        return [pscustomobject]@{ ExitCode = 0; Text = '10.0.303 [C:\Program Files\dotnet\sdk]' }
    }
    if ($Arguments[0] -eq '--version')
    {
        return [pscustomobject]@{ ExitCode = 0; Text = '1.0.0' }
    }
    if ($FilePath -eq 'npm' -and $Arguments[0] -eq 'view')
    {
        return [pscustomobject]@{ ExitCode = 0; Text = '2.0.0' }
    }
    if ($FilePath -eq 'npm' -and $Arguments[0] -eq 'list')
    {
        return [pscustomobject]@{ ExitCode = 0; Text = '{"dependencies":{"@openai/codex":{"version":"1.0.0"},"@anthropic-ai/claude-code":{"version":"1.0.0"},"@deepseek-ai/dsh":{"version":"1.0.0"}}}' }
    }
    if ($FilePath -eq 'winget' -and $Arguments[0] -eq 'list')
    {
        $packageId = $Arguments[2]
        $source = $Arguments[[array]::IndexOf($Arguments, '--source') + 1]
        return [pscustomobject]@{ ExitCode = 0; Text = "Application $packageId 1.0.0 2.0.0 $source" }
    }
    if ($Arguments[0] -eq 'plugin' -and $Arguments[1] -eq 'list')
    {
        $text = if ($script:pluginTestText)
        {
            $script:pluginTestText
        }
        elseif ($FilePath -eq 'codex')
        {
            '{"installed":[{"pluginId":"first"},{"pluginId":"second"}]}'
        }
        else
        {
            '[{"id":"first"}]'
        }
        return [pscustomobject]@{ ExitCode = 0; Text = $text }
    }
    throw "Check-only mode attempted an unexpected command: $FilePath $( $Arguments -join ' ' )"
}

function Start-DotNetSdkMetadataRequest
{
    param($Client, $Uri)
    return [Threading.Tasks.Task]::FromResult([string](Invoke-WebRequest -Uri $Uri).Content)
}

function Invoke-WebRequest
{
    param($Uri, [switch]$UseBasicParsing, $TimeoutSec, $ErrorAction)
    if ($Uri -eq 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json')
    {
        return [pscustomobject]@{ Content = (@{ 'channel-version'='10.0'; releases=@(@{ sdk=@{ version='10.0.304'; files=@(@{name='dotnet-sdk-win-x64.exe';rid='win-x64';url='https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.304/dotnet-sdk-10.0.304-win-x64.exe';hash=('a' * 128)}) } }) } | ConvertTo-Json -Depth 8 -Compress) }
    }
    if ($Uri -notmatch '^https://antigravity-cli-auto-updater-974169037036\.us-central1\.run\.app/manifests/windows_(amd64|arm64)\.json$' -or $TimeoutSec -ne 20)
    {
        throw "Unexpected update check request: $Uri"
    }
    return [pscustomobject]@{ Content = '{"version":"2.0.0"}' }
}

Invoke-UpdaterMain -CheckOnly -Action 'Update' -NoExit
$checkResults = @($script:messages | Where-Object { $_ -match '^=== CHECK ' })
$expectedStages = @((Get-StageDefinitions).Keys)
if ($checkResults.Count -ne $expectedStages.Count)
{
    throw "Expected $( $expectedStages.Count ) check results; received $( $checkResults.Count )"
}
if (@($checkResults | Where-Object { $_ -match 'CHECK AVAILABLE' }).Count -ne 15)
{
    throw 'Available versions were not detected'
}
if (@($checkResults | Where-Object { $_ -match 'CHECK DIRECT' }).Count -ne 2)
{
    throw 'Unsupported comparisons were not marked as direct updates'
}
if (@($checkResults | Where-Object { $_ -match 'CHECK UNKNOWN' }).Count -ne 0)
{
    throw 'Intentional comparison skips were marked as failures'
}
if ($script:HadFailure)
{
    throw 'Check-only dispatcher failed'
}
$uiResults = @($script:messages | Where-Object { $_ -like 'UI_RESULT *' } | ForEach-Object { $_.Substring(10) | ConvertFrom-Json })
if (Compare-Object -ReferenceObject $expectedStages -DifferenceObject @($uiResults.Stage))
{
    throw 'Missing structured results for check-only stages'
}
if (($uiResults | Where-Object Stage -EQ 'OpenCode CLI').Result -ne 'NOT_INSTALLED')
{
    throw 'Absent OpenCode npm packages were not recognized'
}
$cliResult = $uiResults | Where-Object Stage -EQ 'Claude Code'
if ($cliResult.Result -ne 'AVAILABLE' -or $cliResult.Installed -ne '1.0.0' -or $cliResult.Available -ne '2.0.0')
{
    throw 'Structured result lost CLI versions'
}
$agyResult = $uiResults | Where-Object Stage -EQ 'Antigravity CLI'
if ($agyResult.Result -ne 'AVAILABLE' -or $agyResult.Installed -ne '1.0.0' -or $agyResult.Available -ne '2.0.0')
{
    throw 'Structured result lost agy manifest versions'
}
if (($uiResults | Where-Object Stage -EQ 'Codex plugins').Info -ne 'Плагинов: 2' -or
    ($uiResults | Where-Object Stage -EQ 'Claude plugins').Info -ne 'Плагинов: 1')
{
    throw 'Incorrect plugin counts'
}
$script:messages.Clear()
Invoke-UpdaterMain -CheckOnly -Action 'Update' -Vendor 'Разработка' -NoExit
$developmentResults = @($script:messages | Where-Object { $_ -like 'UI_RESULT *' } | ForEach-Object { $_.Substring(10) | ConvertFrom-Json })
if ($developmentResults.Count -ne 6 -or @($developmentResults | Where-Object { -not (Get-DevelopmentPackages).Contains($_.Stage) }).Count)
{
    throw 'Development vendor dispatch crossed the component boundary'
}
$script:messages.Clear()
$script:pluginTestText = '{"installed":[{"pluginId":"first","privateData":"fixture-private-field"}]}'
Invoke-CheckStage 'Codex plugins'
$script:pluginTestText = 'invalid json fixture-private-field'
Invoke-CheckStage 'Codex plugins'
if ($script:messages -match 'fixture-private-field') { throw 'Private plugin data was written to a log' }
if (-not ($script:messages -contains '=== CHECK UNKNOWN: Codex plugins ==='))
{
    throw 'Invalid plugin output was marked as a direct update'
}
$script:pluginTestText = $null

$script:messages.Clear()
Compare-CheckVersions 'test' ([version]'2.0') ([version]'2.0')
Compare-CheckVersions 'test' ([version]'3.0') ([version]'2.0')
Compare-CheckVersions 'test' ([version]'1.0') $null
if (@($script:messages | Where-Object { $_ -match 'CHECK CURRENT' }).Count -ne 2)
{
    throw 'Current versions misclassified'
}
if (-not ($script:messages -match 'CHECK UNKNOWN'))
{
    throw 'Missing latest version misclassified'
}
function Test-Tool
{
    return $false
}
Invoke-CheckStage 'Claude Code'
Invoke-CheckStage 'Claude Desktop'
if (-not ($script:messages -match 'CHECK NOT_INSTALLED: Claude Code'))
{
    throw 'Missing CLI misclassified'
}
if (-not ($script:messages -match 'CHECK ERROR: Claude Desktop'))
{
    throw 'Missing winget misclassified'
}
Write-Output 'PASS: all check-only stages, no modifying commands or restarts, available/current/unknown/error/missing outcomes'

function Test-Tool
{
    return $true
}
function Invoke-CommandCapture
{
    return [pscustomobject]@{ ExitCode = 0; Text = $script:wingetRow }
}
foreach ($case in @(
    @{ Row = 'Antigravity 2.22.0 Google.Antigravity 2.22.0'; Result = 'CURRENT' },
    @{ Row = 'Claude Anthropic.Claude 1.44121.2 2.19675.1'; Result = 'AVAILABLE' },
    @{ Row = 'Claude Anthropic.Claude 1.44121.2 2.19675.1 winget'; Result = 'AVAILABLE' }
))
{
    $script:messages.Clear()
    $script:wingetRow = $case.Row
    $packageId = if ($case.Row -match 'Google')
    {
        'Google.Antigravity'
    }
    else
    {
        'Anthropic.Claude'
    }
    Test-WingetUpdate 'test' $packageId 'winget'
    if (-not ($script:messages -contains "=== CHECK $( $case.Result ): test ==="))
    {
        throw "winget row misparsed: $( $case.Row )"
    }
}

Set-Item Function:\Invoke-CommandCapture -Value $realInvokeCommandCapture
function Invoke-CommandCaptureCore
{
    param($FilePath, $Arguments, $WorkingDirectory, [switch]$NoLogCommand)
    $script:captureCount++
    return [pscustomobject]@{
        ExitCode = $( if ($script:captureCount -eq 1)
        {
            $script:firstExitCode
        }
        else
        {
            0
        } ); Text = ''
    }
}
$script:captureCount = 0
$script:firstExitCode = -1978335231
$result = Invoke-CommandCapture 'winget' @('list') -NoLogCommand
if ($script:captureCount -ne 2 -or $result.ExitCode -ne 0)
{
    throw 'winget initialization retry failed'
}
$script:captureCount = 0
$script:firstExitCode = 123
$result = Invoke-CommandCapture 'winget' @('list') -NoLogCommand
if ($script:captureCount -ne 1 -or $result.ExitCode -ne 123)
{
    throw 'Unrelated winget failure was hidden'
}
Write-Output 'PASS: winget output with/without source column, initialization retry, failure preservation'

function Invoke-LoggedCommand
{
    param($FilePath, $Arguments) $script:commands.Add("$FilePath $( $Arguments -join ' ' )")
}
function Invoke-CommandCapture
{
    param($FilePath, $Arguments)
    $script:commands.Add("$FilePath $( $Arguments -join ' ' )")
    return [pscustomobject]@{ ExitCode = $script:lifecycleExitCode; Text = '' }
}
$script:lifecycleExitCode = 0
$script:commands.Clear()
Invoke-ComponentAction 'Claude Desktop' 'Install'
Invoke-ComponentAction 'Antigravity Desktop' 'Uninstall'
Invoke-ComponentAction 'Codex npm package' 'Install'
Invoke-ComponentAction 'Claude npm package' 'Uninstall'
if ($script:commands.Count -ne 4)
{
    throw 'Unexpected lifecycle commands'
}
if (-not ($script:commands -match 'winget install --id Anthropic.Claude --exact'))
{
    throw 'Missing desktop installation'
}
if (-not ($script:commands -match 'winget uninstall --id Google.Antigravity --exact'))
{
    throw 'Missing desktop removal'
}
if (-not ($script:commands -contains 'npm install -g @openai/codex@latest'))
{
    throw 'Missing npm installation'
}
if (-not ($script:commands -contains 'npm uninstall -g @anthropic-ai/claude-code'))
{
    throw 'Missing npm removal'
}
$script:lifecycleExitCode = 123
$failed = $false
try
{
    Invoke-ComponentAction 'Claude Desktop' 'Uninstall'
}
catch
{
    $failed = $true
}
if (-not $failed)
{
    throw 'Uninstall error incorrectly accepted'
}
$script:lifecycleExitCode = -1978335212
Invoke-ComponentAction 'Claude Desktop' 'Uninstall'
$failed = $false
try
{
    Invoke-ComponentAction 'Codex plugins' 'Uninstall'
}
catch
{
    $failed = $true
}
if (-not $failed)
{
    throw 'Plugin group removal incorrectly accepted'
}
$script:commands.Clear()
$failed = $false
try
{
    Invoke-ComponentAction 'Antigravity CLI' 'Uninstall'
}
catch
{
    $failed = $true
}
if (-not $failed -or $script:commands.Count)
{
    throw 'CLI from an unknown installation was not protected'
}

$script:lifecycleExitCode = 0
$script:commands.Clear()
Invoke-UpdaterMain -Action 'Uninstall' -OnlyStage 'Claude npm package' -Vendor 'Anthropic' -NoExit
if ($script:commands.Count -ne 1 -or $script:commands[0] -ne 'npm uninstall -g @anthropic-ai/claude-code')
{
    throw 'Removal affected another component'
}

function Get-ClaudeDesktopWingetState
{
    return [pscustomobject]@{ IsInstalled = $false }
}
function Get-CodexDesktopWingetState
{
    return [pscustomobject]@{ IsInstalled = $false }
}
function Ensure-UpdateServicesRunning
{
}
$script:commands.Clear()
Update-ClaudeDesktop
Update-CodexDesktop
if ($script:commands.Count)
{
    throw 'Update installed an absent application'
}
Write-Output 'PASS: separate install/remove commands, uninstall errors, absent packages, plugin guard, selected-component dispatch, updates do not install absent apps'

foreach ($case in @(
    @{ Left = '2.56.1'; Right = '2.56.1.2'; Expected = -1 },
    @{ Left = '2.56.1.2'; Right = '2.56.1'; Expected = 1 },
    @{ Left = '2.56.1'; Right = '2.56.1.0'; Expected = 0 },
    @{ Left = '1.2'; Right = '1.2.3'; Expected = -1 },
    @{ Left = '1.2.3'; Right = '1.2'; Expected = 1 },
    @{ Left = '0.163.0-alpha.5'; Right = '0.163.0-alpha.11'; Expected = -1 },
    @{ Left = '0.163.0-alpha.11'; Right = '0.163.0-alpha.5'; Expected = 1 },
    @{ Left = '0.163.0-alpha.5'; Right = '0.162.1'; Expected = 1 },
    @{ Left = '0.163.0-alpha.5'; Right = '0.163.0'; Expected = -1 },
    @{ Left = '0.163.0'; Right = '0.163.0-alpha.5'; Expected = 1 },
    @{ Left = '0.163.0-alpha.5+build.1'; Right = '0.163.0-alpha.5+build.2'; Expected = 0 },
    @{ Left = '1.0.0-beta.2'; Right = '1.0.0-rc.1'; Expected = -1 },
    @{ Left = '1.0.0-alpha'; Right = '1.0.0-alpha.1'; Expected = -1 },
    @{ Left = '1.0.0-alpha.9.2'; Right = '1.0.0-alpha.10'; Expected = -1 },
    @{ Left = '1.0.0-1'; Right = '1.0.0-alpha'; Expected = -1 }
))
{
    if (([Math]::Sign((Compare-PackageVersions $case.Left $case.Right))) -ne $case.Expected)
    {
        throw "Incorrect version precedence: $( $case.Left ) / $( $case.Right )"
    }
}
if ((ConvertTo-VersionOrNull 'codex-cli 0.163.0-alpha.5') -ne '0.163.0-alpha.5')
{
    throw 'Prerelease suffix was lost'
}
if ((Get-NpmReleaseChannel '0.163.0-alpha.5') -ne 'alpha')
{
    throw 'Wrong alpha channel'
}
if ((Get-NpmReleaseChannel '0.162.1') -ne 'latest')
{
    throw 'Wrong stable channel'
}

$script:installedCli = '0.163.0-alpha.5'
$script:alphaVersion = '0.163.0-alpha.11'
$script:stopCount = 0
$script:installerCount = 0
$script:codexCommandPath = Join-Path $env:LOCALAPPDATA 'Programs\OpenAI\Codex\bin\codex.exe'
function Stop-CodexProcess
{
    $script:stopCount++
}
function Get-Command
{
    param($Name, $ErrorAction)
    return [pscustomobject]@{ Source = $script:codexCommandPath }
}
function Invoke-CommandCapture
{
    param($FilePath, $Arguments, [switch]$NoLogCommand)
    $script:commands.Add("$FilePath $( $Arguments -join ' ' )")
    $text = switch ($Arguments[0])
    {
        '--version' {
            "codex-cli $script:installedCli"
        }
        'prefix' {
            'C:\mock-npm'
        }
        'list' {
            '{"dependencies":{"@openai/codex":{"version":"' + $script:installedCli + '"}}}'
        }
        'view' {
            if ($Arguments[2] -eq 'dist-tags.alpha')
            {
                $script:alphaVersion
            }
            else
            {
                '0.162.1'
            }
        }
        default {
            throw 'Unexpected command'
        }
    }
    return [pscustomobject]@{ ExitCode = 0; Text = $text }
}
function Invoke-LoggedCommand
{
    param($FilePath, $Arguments)
    $script:commands.Add("$FilePath $( $Arguments -join ' ' )")
    $script:installedCli = '0.163.0-alpha.11'
}
function Invoke-WebRequest
{
    param($Uri, $OutFile, [switch]$UseBasicParsing)
    if ($Uri -ne 'https://chatgpt.com/codex/install.ps1')
    {
        throw 'Unexpected installer URL'
    }
    $script:installerCount++
    Set-Content -LiteralPath $OutFile -Value '# Mock installer, never executed'
}
$script:messages.Clear()
$script:commands.Clear()
Invoke-CheckStage 'Active Codex CLI'
if (-not ($script:messages -contains '=== CHECK AVAILABLE: Active Codex CLI ==='))
{
    throw 'Alpha update not detected'
}
if (-not ($script:commands -contains 'npm view @openai/codex dist-tags.alpha --silent'))
{
    throw 'Alpha channel was not queried'
}
if ($script:stopCount -or $script:installerCount)
{
    throw 'Prerelease check changed software'
}

$previousNonInteractive = $env:CODEX_NON_INTERACTIVE
Update-ActiveCodexCli
if ($script:installerCount -ne 1 -or $script:stopCount -ne 1)
{
    throw 'Standalone prerelease installer was not used'
}
if (-not ($script:commands -match '-Release 0.163.0-alpha.11$'))
{
    throw 'Standalone update did not pin the alpha version'
}
if ($env:CODEX_NON_INTERACTIVE -ne $previousNonInteractive)
{
    throw 'Installer environment was not restored'
}
if ($script:commands -contains 'codex update')
{
    throw 'Prerelease invoked stable updater'
}

$script:commands.Clear()
$script:codexCommandPath = 'C:\mock-npm\codex.cmd'
Update-CodexPrerelease '0.163.0-alpha.11'
if (-not ($script:commands -contains 'npm install -g @openai/codex@0.163.0-alpha.11'))
{
    throw 'Active npm CLI update did not pin its release'
}
$script:codexCommandPath = 'C:\unknown-installer\codex.exe'
$previousStops = $script:stopCount
$failed = $false
try
{
    Update-CodexPrerelease '0.163.0-alpha.11'
}
catch
{
    $failed = $true
}
if (-not $failed -or $script:stopCount -ne $previousStops)
{
    throw 'Unknown installation was not protected before shutdown'
}
$script:codexCommandPath = Join-Path $env:LOCALAPPDATA 'Programs\OpenAI\Codex\bin\codex.exe'

$script:installedCli = '0.163.0-alpha.5'
$script:commands.Clear()
Update-NpmGlobalPackage '@openai/codex' 'Codex CLI'
if (-not ($script:commands -contains 'npm install -g @openai/codex@0.163.0-alpha.11'))
{
    throw 'npm prerelease update did not preserve channel'
}

$script:installedCli = '0.163.0-alpha.5'
$script:alphaVersion = ''
$script:messages.Clear()
$script:commands.Clear()
Invoke-CheckStage 'Active Codex CLI'
if (-not ($script:messages -contains '=== CHECK ERROR: Active Codex CLI ==='))
{
    throw 'Missing alpha tag was not reported as a check error'
}
$failed = $false
try
{
    Update-ActiveCodexCli
}
catch
{
    $failed = $true
}
if (-not $failed -or ($script:commands -contains 'codex update'))
{
    throw 'Missing alpha tag allowed a stable update'
}
$script:alphaVersion = '0.162.1'
if ($null -ne (Get-NpmLatestVersion '@openai/codex' '0.163.0-alpha.5'))
{
    throw 'Wrong-channel tag was accepted'
}

$script:installedCli = '0.163.0-alpha.11'
$script:alphaVersion = '0.163.0-alpha.11'
$script:commands.Clear()
Update-ActiveCodexCli
if ($script:installerCount -ne 1)
{
    throw 'Current alpha version was reinstalled'
}
$script:installedCli = '0.162.1'
$script:commands.Clear()
Invoke-CheckStage 'Active Codex CLI'
if (-not ($script:commands -contains 'npm view @openai/codex version --silent'))
{
    throw 'Stable lookup changed channel'
}
Write-Output 'PASS: prerelease parsing and precedence, alpha/stable lookups, read-only alpha checks, pinned native/npm updates, missing/wrong channels, current alpha skip'

$script:dshVersion = '0.2.1-rc.5'
function Invoke-CommandCapture
{
    param($FilePath, $Arguments, [switch]$NoLogCommand)
    $script:commands.Add("$FilePath $( $Arguments -join ' ' )")
    if ($FilePath -eq 'npm' -and $Arguments[0] -eq 'list')
    {
        return [pscustomobject]@{ ExitCode = 0; Text = ('{"dependencies":{"@deepseek-ai/dsh":{"version":"' + $script:dshVersion + '"}}}') }
    }
    if ($FilePath -eq 'npm' -and ($Arguments -join ' ') -eq 'view @deepseek-ai/dsh version --silent')
    {
        return [pscustomobject]@{ ExitCode = 0; Text = '0.2.1-rc.6' }
    }
    throw 'Unexpected DSH command'
}
function Invoke-LoggedCommand
{
    param($FilePath, $Arguments)
    $script:commands.Add("$FilePath $( $Arguments -join ' ' )")
    $script:dshVersion = '0.2.1-rc.6'
}
$script:messages.Clear()
$script:commands.Clear()
Invoke-UpdaterMain -CheckOnly -Action 'Update' -Vendor 'DeepSeek' -NoExit
$dshResults = @($script:messages | Where-Object { $_ -like 'UI_RESULT *' } | ForEach-Object { $_.Substring(10) | ConvertFrom-Json })
if ($dshResults.Count -ne 1 -or $dshResults[0].Stage -ne 'DSH' -or $dshResults[0].Result -ne 'AVAILABLE' -or ($script:commands -match 'npm install'))
{
    throw 'DSH vendor check crossed a component boundary, changed software or missed the RC update'
}
Update-NpmGlobalPackage '@deepseek-ai/dsh' 'DSH'
if (-not ($script:commands -contains 'npm install -g @deepseek-ai/dsh@0.2.1-rc.6'))
{
    throw 'DSH update did not install the compared latest version'
}
Invoke-ComponentAction 'DSH' 'Install'
Invoke-ComponentAction 'DSH' 'Uninstall'
if (-not ($script:commands -contains 'npm install -g @deepseek-ai/dsh@latest') -or -not ($script:commands -contains 'npm uninstall -g @deepseek-ai/dsh'))
{
    throw 'DSH lifecycle did not use its npm package'
}
Write-Output 'PASS: DSH vendor isolation, read-only RC comparison through latest, pinned update and npm install/uninstall'

$script:messages.Clear()
$script:postActionUpdated = $false
function Update-ClaudeCode
{
    $script:postActionUpdated = $true
}
function Start-CodexProcess
{
}
function Start-ClaudeDesktopProcess
{
}
function Get-ToolVersion
{
    param([string]$ToolName)
    if (-not $script:postActionUpdated)
    {
        throw 'Post-action check ran before the update'
    }
    return '2.2.1'
}
function Get-NpmLatestVersion
{
    return '2.2.1'
}
Invoke-UpdaterMain -Action 'Update' -OnlyStage 'Claude Code' -Vendor 'Anthropic' -NoExit
$postAction = @($script:messages | Where-Object { $_ -like 'UI_RESULT *' } | ForEach-Object { $_.Substring(10) | ConvertFrom-Json })
if ($postAction.Count -ne 1 -or $postAction[0].Stage -ne 'Claude Code' -or $postAction[0].Installed -ne '2.2.1')
{
    throw 'Dispatcher did not publish the post-update version'
}

$script:messages.Clear()
function Update-ClaudeCode
{
    throw 'simulated updater failure after partial install'
}
$failedDispatch = $false
try
{
    Invoke-UpdaterMain -Action 'Update' -OnlyStage 'Claude Code' -Vendor 'Anthropic' -NoExit
}
catch
{
    $failedDispatch = $true
}
if (-not $failedDispatch -or -not ($script:messages -contains '=== FAILED: Claude Code ==='))
{
    throw 'Failed update did not report failure'
}
$postFailedAction = @($script:messages | Where-Object { $_ -like 'UI_RESULT *' } | ForEach-Object { $_.Substring(10) | ConvertFrom-Json })
if ($postFailedAction.Count -ne 1 -or $postFailedAction[0].Stage -ne 'Claude Code' -or $postFailedAction[0].Installed -ne '2.2.1')
{
    throw 'Dispatcher skipped post-action version check after an update failure'
}

. (Join-Path $scriptsDirectory 'Update-Codex.ps1')
Set-Item Function:\Invoke-LoggedCommand -Value $realInvokeLoggedCommand
Set-Item Function:\Stop-CodexProcess -Value $realStopCodexProcess
$logPath = Join-Path ([IO.Path]::GetTempPath()) "AIUpdater-stderr-test-$([guid]::NewGuid().ToString('N')).log"
try
{
    Set-Content -LiteralPath $logPath -Encoding UTF8 -Value ''
    Invoke-LoggedCommand -FilePath 'cmd.exe' -Arguments @('/c', 'echo npm warn EBADENGINE Unsupported engine 1>&2 & echo added 1 package & exit /b 0')
    $loggedLines = Get-Content -LiteralPath $logPath
    if (-not ($loggedLines -match 'npm warn EBADENGINE Unsupported engine') -or -not ($loggedLines -match 'added 1 package') -or ($loggedLines -match 'RemoteException|NativeCommandError'))
    {
        throw 'Invoke-LoggedCommand corrupted or failed on stderr warnings with exit code 0'
    }
    $captureRes = Invoke-CommandCaptureCore -FilePath 'cmd.exe' -Arguments @('/c', 'echo npm warn EBADENGINE 1>&2 & echo 0.2.2-rc.1 & exit /b 0') -NoLogCommand
    if ($captureRes.ExitCode -ne 0 -or $captureRes.Text -notmatch 'npm warn EBADENGINE' -or $captureRes.Text -notmatch '0\.2\.2-rc\.1' -or $captureRes.Text -match 'RemoteException|NativeCommandError')
    {
        throw 'Invoke-CommandCaptureCore failed or formatted ErrorRecord noise on stderr warnings'
    }
    $nonZeroFailed = $false
    try
    {
        Invoke-LoggedCommand -FilePath 'cmd.exe' -Arguments @('/c', 'echo npm ERR! code E404 1>&2 & exit /b 2')
    }
    catch
    {
        $nonZeroFailed = $true
    }
    if (-not $nonZeroFailed)
    {
        throw 'Invoke-LoggedCommand accepted a non-zero exit code'
    }
}
finally
{
    Remove-Item -LiteralPath $logPath -Force -ErrorAction SilentlyContinue
}

$script:desktopPackageCalls = [System.Collections.Generic.List[hashtable]]::new()
function Invoke-CommandInDesktopPackage
{
    param($PackageFamilyName, $AppId, $Command, $Args, $PreventBreakaway)
    $commandArgs = [string]$PSBoundParameters['Args']
    $script:desktopPackageCalls.Add(@{ Command = $Command; Args = $commandArgs })
    if ($commandArgs -match '-EncodedCommand\s+([A-Za-z0-9+/=]+)')
    {
        $decoded = [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String($Matches[1]))
        if ($decoded -match '\$resultPath\s*=\s*''([^'']+)''')
        {
            @{ Success = $true; Updates = @() } | ConvertTo-Json | Set-Content -LiteralPath $Matches[1] -Encoding UTF8
        }
    }
}
$null = Get-CodexPackagedStoreUpdateState
$statusFile = Start-CodexPackagedStoreInstall
Remove-Item -LiteralPath $statusFile -Force -ErrorAction SilentlyContinue
if ($script:desktopPackageCalls.Count -ne 2 -or @($script:desktopPackageCalls | Where-Object { $_.Command -ne 'C:\Windows\System32\conhost.exe' -or $_.Args -notmatch '^--headless\s+.*-WindowStyle Hidden' }).Count -gt 0)
{
    throw 'Packaged Store helper did not run through headless conhost'
}

$script:codexWasStopped = $false
$script:startedInteractiveApp = $false
function Get-CodexDesktopProcesses
{
    return @()
}
function Start-Process
{
    $script:startedInteractiveApp = $true
}
Stop-CodexProcess
if ($script:startedInteractiveApp)
{
    throw 'Stop-CodexProcess opened a visible application window'
}
Write-Output 'PASS: dispatcher publishes a structured version result after updating the selected component, stderr warnings do not fail exit 0, headless Store helpers'

# The deployment policy and external command are both isolated from the host.
$script:guardCalls = [Collections.Generic.List[string]]::new()
$script:events = [Collections.Generic.List[string]]::new()
$script:guardFile = (Resolve-Path -LiteralPath (Join-Path $scriptsDirectory 'Update-Codex.ps1')).ProviderPath
$script:guardHost = [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
$script:guardHash = (Get-FileHash -LiteralPath $script:guardFile -Algorithm SHA256).Hash
$script:guardEnabled = $true
$script:failGuard = $false
$script:failStage = $false
function Get-CodexFirewallGuard
{
    if ($script:guardEnabled)
    {
        return [pscustomobject]@{ Script = $script:guardFile; HostPath = $script:guardHost; Hash = $script:guardHash }
    }
}
function Invoke-LoggedCommand
{
    param($FilePath, $Arguments)
    if ($FilePath -ne $script:guardHost -or $Arguments.Count -ne 8 -or
        $Arguments[3] -ne $script:guardFile -or ($Arguments[4..6] -join ' ') -ne '-Action Apply -Scope')
    {
        throw 'Unexpected firewall command'
    }
    $script:guardCalls.Add($Arguments[7])
    $script:events.Add('guard')
    if ($script:failGuard) { throw 'guard failure' }
}
function Invoke-CheckStage { param($Stage) $script:events.Add('check') }
function Invoke-StageUpdate
{
    param($Stage)
    $script:events.Add('update')
    if ($script:failStage) { throw 'partly updated' }
}
function Invoke-ComponentAction { param($Stage, $Action) $script:events.Add($Action) }
function Start-CodexProcess { $script:events.Add('restart') }
function Start-ClaudeDesktopProcess { }
function Write-AppxEvents { }
function Assert-CodexDispatch
{
    param($Stage, $Action, $Expected, [switch]$ReadOnly, [switch]$Failure)
    $script:events.Clear()
    $script:guardCalls.Clear()
    $failed = $false
    try { Invoke-UpdaterMain -OnlyStage $Stage -Action $Action -CheckOnly:$ReadOnly -NoExit }
    catch
    {
        if ($_.Exception.Message -ne 'Updater run completed with errors') { throw }
        $failed = $true
    }
    if ($failed -ne [bool]$Failure -or ($script:events -join ',') -ne $Expected)
    {
        throw "Unexpected Codex dispatch for $Stage $Action. Failed=$failed, events=$($script:events -join ',')"
    }
}
Assert-CodexDispatch 'Active Codex CLI' 'Update' 'check' -ReadOnly
Assert-CodexDispatch 'Active Codex CLI' 'Update' 'update,guard,check,restart'
if ($script:guardCalls[0] -ne 'Standalone') { throw 'Wrong CLI scope' }
Assert-CodexDispatch 'Codex desktop' 'Install' 'Install,guard,check,restart'
if ($script:guardCalls[0] -ne 'Desktop') { throw 'Wrong desktop scope' }
Assert-CodexDispatch 'Active Codex CLI' 'Uninstall' 'Uninstall'
Assert-CodexDispatch 'Claude Code' 'Update' 'update,check,restart'
$script:guardEnabled = $false
Assert-CodexDispatch 'Active Codex CLI' 'Update' 'update,check,restart'
$script:guardEnabled = $true
$script:failStage = $true
Assert-CodexDispatch 'Active Codex CLI' 'Update' 'update,guard,check' -Failure
$script:failStage = $false
$script:failGuard = $true
Assert-CodexDispatch 'Active Codex CLI' 'Update' 'update,guard,check' -Failure
$script:failGuard = $false
foreach ($invalidHash in @('wrong', ('0' * 64)))
{
    $script:guardHash = $invalidHash
    Assert-CodexDispatch 'Active Codex CLI' 'Update' 'update,check' -Failure
}
Write-Output 'PASS: optional Codex firewall guard, scope, hash, failures, retries and read-only checks'
