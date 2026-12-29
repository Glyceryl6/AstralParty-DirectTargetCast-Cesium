<#
.SYNOPSIS
    一键构建、打包并把 Mod 部署到游戏 ModLoader 目录。

.DESCRIPTION
    把本脚本复制到任意 CesiumLoader Mod 项目根目录后直接执行即可。
    默认流程：apcsm build -> apcsm package -> 用 7-Zip 解压最新压缩包到 Mod 目录。
    脚本会根据当前项目目录和压缩包内部结构自动识别 Mod，不需要手动设置 Mod 名称、版本或 $zip。
    解压只覆盖压缩包内的文件，不会删除 Mod 目录里已有的 config.json 等用户配置。

.PARAMETER ProjectDir
    Mod 项目目录，默认是脚本所在目录。

.PARAMETER ModsDir
    游戏 ModLoader 的 mods 目录。默认使用本机固定路径。

.PARAMETER ZipPath
    显式指定要部署的压缩包。省略时自动选用项目目录中最新且属于当前 Mod 的 zip。

.PARAMETER SevenZipPath
    7-Zip 可执行文件路径。

.PARAMETER DeployOnly
    只部署已有压缩包，不执行 apcsm build 和 apcsm package。

.PARAMETER SkipBuild
    跳过 apcsm build。

.PARAMETER SkipPackage
    跳过 apcsm package（直接部署已有压缩包）。

.EXAMPLE
    .\Publish-Mod.ps1

    依次执行构建、打包并部署。

.EXAMPLE
    .\Publish-Mod.ps1 -DeployOnly

    不重新构建打包，只部署项目目录中最新的 Mod 压缩包。
#>
[CmdletBinding()]
param(
    [string]$ProjectDir,
    [string]$ModsDir = 'G:\Steam\steamapps\common\Astral Party\8vJXn6CN\AstralParty_ModLoader\mods',
    [string]$ZipPath,
    [string]$SevenZipPath = 'C:\7-Zip\7z.exe',
    [switch]$DeployOnly,
    [switch]$SkipBuild,
    [switch]$SkipPackage
)

$ErrorActionPreference = 'Stop'

function Get-ModPackageFolder {
    param(
        [Parameter(Mandatory = $true)][string]$Path
    )

    try {
        $archive = [System.IO.Compression.ZipFile]::OpenRead($Path)
        try {
            $packages = @{}
            foreach ($entry in $archive.Entries) {
                $name = $entry.FullName -replace '\\', '/'
                $slash = $name.IndexOf('/')
                if ($slash -le 0) { continue }
                $folder = $name.Substring(0, $slash)
                $file = $name.Substring($slash + 1)
                if ($file -ine ($folder + '.dll') -and $file -ine ($folder + '.json')) { continue }
                if (-not $packages.ContainsKey($folder)) {
                    $packages[$folder] = @{ Dll = $false; Json = $false }
                }
                if ($file -ieq ($folder + '.dll')) { $packages[$folder]['Dll'] = $true }
                if ($file -ieq ($folder + '.json')) { $packages[$folder]['Json'] = $true }
            }
            $complete = @($packages.Keys | Where-Object { $packages[$_]['Dll'] -and $packages[$_]['Json'] })
            if ($complete.Count -eq 1) { return $complete[0] }
            return $null
        }
        finally {
            $archive.Dispose()
        }
    }
    catch {
        return $null
    }
}

function Get-SidecarTextValue {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Name
    )

    try {
        $text = [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8)
        $match = [regex]::Match($text, '"' + [regex]::Escape($Name) + '"\s*:\s*"([^"]+)"')
        if ($match.Success) { return $match.Groups[1].Value }
    }
    catch { }
    return $null
}

if ($DeployOnly) {
    $SkipBuild = $true
    $SkipPackage = $true
}

if ([string]::IsNullOrWhiteSpace($ProjectDir)) {
    if (-not [string]::IsNullOrWhiteSpace($PSScriptRoot)) {
        $ProjectDir = $PSScriptRoot
    }
    elseif ($MyInvocation.MyCommand.Path) {
        $ProjectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
    }
    else {
        throw '无法确定 Mod 项目目录，请使用 -ProjectDir 指定。'
    }
}

$ProjectDir = (Resolve-Path -LiteralPath $ProjectDir).Path
$directoryName = Split-Path -Leaf $ProjectDir
$csproj = Get-ChildItem -LiteralPath $ProjectDir -File -Filter '*.csproj' |
    Where-Object { $_.BaseName -ieq $directoryName } | Select-Object -First 1
if ($null -eq $csproj) {
    $csproj = Get-ChildItem -LiteralPath $ProjectDir -File -Filter '*.csproj' | Select-Object -First 1
}
if ($null -eq $csproj) { throw "项目目录中找不到 .csproj 文件：$ProjectDir" }
$projectName = $csproj.BaseName

$sidecar = Join-Path $ProjectDir ($projectName + '.json')
$modId = $projectName
if (Test-Path -LiteralPath $sidecar -PathType Leaf) {
    $id = Get-SidecarTextValue -Path $sidecar -Name 'id'
    if (-not [string]::IsNullOrWhiteSpace($id)) { $modId = $id }
}

if (-not $SkipBuild -or -not $SkipPackage) {
    $apcsmCommand = Get-Command apcsm -ErrorAction SilentlyContinue
    if ($null -eq $apcsmCommand) {
        throw '找不到 apcsm 命令。请确认已安装 CesiumLoader 的 apcsm 工具，并且它位于 PATH 中。'
    }
    $apcsm = if ($apcsmCommand.Source) { $apcsmCommand.Source } else { 'apcsm' }

    if (-not $SkipBuild) {
        Write-Host "[build] $projectName : apcsm build"
        & $apcsm build $ProjectDir
        if ($LASTEXITCODE -ne 0) { throw "apcsm build 失败（退出码 $LASTEXITCODE）。" }
    }
    if (-not $SkipPackage) {
        Write-Host "[package] $projectName : apcsm package"
        & $apcsm package $ProjectDir
        if ($LASTEXITCODE -ne 0) { throw "apcsm package 失败（退出码 $LASTEXITCODE）。" }
    }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction SilentlyContinue

$zip = $null
$packageFolder = $null
if ($ZipPath) {
    $zip = Get-Item -LiteralPath $ZipPath -ErrorAction Stop
    $packageFolder = Get-ModPackageFolder -Path $zip.FullName
    if ($null -eq $packageFolder) {
        throw "压缩包结构不符合 CesiumLoader Mod 包（需要 <名称>/<名称>.dll 和 <名称>/<名称>.json）：$($zip.FullName)"
    }
}
else {
    $candidates = Get-ChildItem -LiteralPath $ProjectDir -File -Filter '*.zip' |
        Sort-Object LastWriteTimeUtc -Descending
    foreach ($candidate in $candidates) {
        $folder = Get-ModPackageFolder -Path $candidate.FullName
        if ($null -eq $folder) { continue }
        if (-not ($folder -ieq $modId -or $folder -ieq $projectName)) { continue }
        $zip = $candidate
        $packageFolder = $folder
        break
    }
    if ($null -eq $zip) {
        throw "项目目录中找不到属于 $modId 的 Mod 压缩包：$ProjectDir。请先执行 apcsm package，或使用 -ZipPath 指定压缩包。"
    }
}

if (-not (Test-Path -LiteralPath $ModsDir -PathType Container)) {
    throw "找不到 ModLoader 的 mods 目录：$ModsDir。可检查游戏安装位置，或用 -ModsDir 指定。"
}
if (-not (Test-Path -LiteralPath $SevenZipPath -PathType Leaf)) {
    throw "找不到 7-Zip：$SevenZipPath。可用 -SevenZipPath 指定。"
}

Write-Host "[deploy] $($zip.FullName)"
Write-Host "[deploy] -> $ModsDir"
& $SevenZipPath x $zip.FullName "-o$ModsDir" -aoa -y
if ($LASTEXITCODE -ne 0) {
    throw "7-Zip 解压失败（退出码 $LASTEXITCODE）。请确认游戏已关闭，并且 Mod 文件没有被占用。"
}

$installedDir = Join-Path $ModsDir $packageFolder
$installedDll = Join-Path $installedDir ($packageFolder + '.dll')
$installedJson = Join-Path $installedDir ($packageFolder + '.json')
if (-not (Test-Path -LiteralPath $installedDll -PathType Leaf) -or
    -not (Test-Path -LiteralPath $installedJson -PathType Leaf)) {
    throw "解压完成后没有找到 $packageFolder 的 DLL/JSON：$installedDir"
}

$version = Get-SidecarTextValue -Path $installedJson -Name 'version'
if ($version) { Write-Host "[done] $packageFolder $version -> $installedDir" }
else { Write-Host "[done] $packageFolder -> $installedDir" }
