function Get-NvmDefaultVersion
{
    param([bool]$Modern)
    $command = if ($Modern) { 'default' } else { 'current' }
    $result = Invoke-CommandCapture 'nvm' @($command) -NoLogCommand
    if ($result.ExitCode -ne 0 -or $result.Text -notmatch '(?im)^[ \t]*(?:Default\s*:\s*)?v?(\d+\.\d+\.\d+)[ \t]*\r?$')
    {
        throw 'NVM не подтвердил версию Node.js по умолчанию.'
    }
    return $Matches[1]
}

function Get-NvmGlobalTools
{
    param([string]$Prefix)
    try { $dependencies = Read-NpmGlobalList @('--prefix', $Prefix) }
    catch { throw 'Не удалось прочитать список глобальных пакетов npm. Проверьте npm list -g --depth=0.' }
    $tools = @{}
    if ($null -eq $dependencies) { throw 'Список npm неполный. Проверьте npm list -g --depth=0.' }
    foreach ($entry in $dependencies.Value.PSObject.Properties)
    {
        if ($entry.Name -in @('npm', 'corepack')) { continue }
        if ($entry.Name -notmatch '\A(?:@[\w~-][\w.~-]*/)?[\w~-][\w.~-]*\z' -or
            $entry.Value.version -isnot [string] -or $entry.Value.version -notmatch '^\d+\.\d+\.\d+[-+.\w]*$')
        {
            throw 'В списке npm есть пакет без подтверждённого имени или версии. Проверьте npm list -g --depth=0.'
        }
        $tools[$entry.Name] = $entry.Value.version
    }
    return $tools
}

function Get-NvmPackageCommands
{
    param([string]$Prefix, [string]$Name, [string]$Version)
    $module = Join-Path $Prefix "node_modules\$Name"
    $manifest = Get-Content -LiteralPath (Join-Path $module 'package.json') -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
    if ($manifest.name -cne $Name -or $manifest.version -cne $Version) { throw 'Не совпадает версия npm-пакета.' }
    if ($null -eq $manifest.bin) { return }
    $bins = $manifest.bin
    if ($bins -is [string]) { $bins = [pscustomobject]@{ ($Name.Split('/')[-1]) = $bins } }
    if ($bins -isnot [pscustomobject]) { throw 'Не удалось проверить команды npm-пакета.' }
    foreach ($entry in $bins.PSObject.Properties)
    {
        if ($entry.Name -notmatch '^[\w~-][\w.~-]*$' -or $entry.Value -isnot [string]) { throw 'Не удалось проверить команду npm.' }
        $file = [IO.Path]::GetFullPath([IO.Path]::Combine($module, $entry.Value))
        if (-not $file.StartsWith($module + '\', [StringComparison]::OrdinalIgnoreCase) -or
            -not (Test-Path -LiteralPath $file -PathType Leaf) -or
            -not (Test-Path -LiteralPath (Join-Path $Prefix "$($entry.Name).cmd") -PathType Leaf))
        {
            throw 'Отсутствует исполняемый файл или команда npm.'
        }
        $entry.Name
    }
}

function Get-NvmSwitchPlan
{
    param([string]$Source, [string]$Target)
    $node = (Get-Command node -ErrorAction Stop).Source
    $modern = $node -match '\\\.(shim|nodejs)\\'
    if ((Get-NvmDefaultVersion $modern) -ne $Source)
    {
        throw 'Активная Node.js отличается от версии NVM по умолчанию. Проверьте закреплённую версию проекта.'
    }
    $prefix = if ($modern) { Get-NvmShimPrefix $node } else { Get-NpmPrefix }
    $homeDir = Split-Path -Parent (Get-Command nvm -ErrorAction Stop).Source
    if ($modern) { $homeDir = Join-Path $homeDir 'installs' }
    elseif ($env:NVM_HOME) { $homeDir = $env:NVM_HOME }
    $from = Join-Path $homeDir "v$Source"
    $to = Join-Path $homeDir "v$Target"
    if (-not $modern -and $env:NVM_SYMLINK -and $prefix -eq $env:NVM_SYMLINK)
    {
        $link = Get-Item -LiteralPath $prefix -Force -ErrorAction Stop
        if (@($link.Target)[0] -eq $from) { $prefix = $from }
    }
    if ($prefix -ne $from) { throw 'Путь npm не соответствует текущей версии NVM. Проверьте npm prefix -g.' }
    $tools = Get-NvmGlobalTools $prefix
    $missing = @(foreach ($name in ($tools.Keys | Sort-Object))
    {
        try
        {
            $commands = @(Get-NvmPackageCommands $prefix $name $tools[$name])
            $destinations = @(Get-NvmPackageCommands $to $name $tools[$name])
            if (@($commands | Where-Object { $_ -notin $destinations }).Count) { throw 'Набор команд отличается.' }
        }
        catch { "$name@$($tools[$name])" }
    })
    $warning = if ($missing.Count)
    {
        "Перед переключением на Node.js $Target проверьте пакеты и их команды в обеих версиях NVM. Требуются $($missing -join ', '). Активная версия сохранена."
    }
    return [pscustomobject]@{
        Warning = $warning
        Installed = (Test-Path -LiteralPath (Join-Path $to 'node.exe') -PathType Leaf)
        Modern = $modern
        Root = $homeDir
        Packages = $tools
    }
}

function Assert-NvmSwitchResult
{
    param($Plan, [string]$Version)
    if ((Get-ToolVersion 'node') -ne $Version -or (Get-NvmDefaultVersion $Plan.Modern) -ne $Version)
    {
        throw "Не удалось подтвердить активную Node.js $Version. Проверьте версию проекта и NVM."
    }
    $prefix = Get-NpmPrefix
    $expected = Join-Path $Plan.Root "v$Version"
    if (-not $Plan.Modern -and $prefix -eq $env:NVM_SYMLINK)
    {
        $prefix = @((Get-Item -LiteralPath $prefix -Force -ErrorAction Stop).Target)[0]
    }
    if ($prefix -ne $expected) { throw "Для Node.js $Version выбран другой каталог npm." }
    $current = Get-NvmGlobalTools $prefix
    foreach ($name in $Plan.Packages.Keys)
    {
        if ($current[$name] -cne $Plan.Packages[$name]) { throw "Не подтверждён пакет $name для Node.js $Version." }
        $null = Get-NvmPackageCommands $prefix $name $current[$name]
    }
}

function Invoke-NvmSwitch
{
    param([string]$Source, [string]$Target)
    $plan = Get-NvmSwitchPlan $Source $Target
    if ($plan.Warning) { throw $plan.Warning }
    Assert-NvmSwitchResult $plan $Source
    try
    {
        if (-not $plan.Installed)
        {
            Invoke-LoggedCommand 'nvm' @('install', $Target)
            Assert-NvmSwitchResult $plan $Source
        }
        Invoke-LoggedCommand 'nvm' @('use', $Target)
        Assert-NvmSwitchResult $plan $Target
    }
    catch
    {
        $failure = $_.Exception.Message
        try
        {
            $active = Get-NvmDefaultVersion $plan.Modern
            if ($active -ne $Target -and $active -ne $Source) { throw "В NVM выбрана другая версия $active." }
            if ($active -eq $Target) { Invoke-LoggedCommand 'nvm' @('use', $Source) }
            Assert-NvmSwitchResult $plan $Source
        }
        catch
        {
            throw "$failure Не удалось подтвердить возврат к Node.js $Source. Проверьте nvm list и npm list -g. $($_.Exception.Message)"
        }
        throw "$failure Сохранена исходная Node.js $Source и её глобальные пакеты."
    }
}
