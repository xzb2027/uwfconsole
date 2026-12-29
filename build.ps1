#requires -Version 7.0
<#
UWF 系统保护控制台一键构建脚本（仓库根目录）
用法：
  pwsh -ExecutionPolicy Bypass -File .\build.ps1 -CheckOnly
  pwsh -ExecutionPolicy Bypass -File .\build.ps1
  pwsh -ExecutionPolicy Bypass -File .\build.ps1 -DotnetExe D:\DevTools\dotnet\dotnet.exe
说明：
  1) 先发布主程序到 UwfConsole\publish，再发布安装器（安装器把主程序 exe 与 README 作为嵌入资源打包，顺序不能反）。
  2) 默认输出到 dist\UwfConsoleSetup-v2.2.exe 与 dist\UwfConsole-v2.2.exe。
  3) TEMP / DOTNET_CLI_HOME / NUGET_PACKAGES 全部指向仓库内 _build，构建过程不写 C 盘用户目录。
#>
[CmdletBinding()]
param(
    [string]$OutputDir = '',
    [string]$DotnetExe = '',
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

function Fail([string]$message) {
    Write-Host "错误：$message" -ForegroundColor Red
    exit 1
}

# ---- 版本与文件一致性 ----
$versionFile = Join-Path $root 'VERSION.txt'
if (-not (Test-Path -LiteralPath $versionFile)) { Fail '缺少 VERSION.txt' }
$versionMatch = Select-String -LiteralPath $versionFile -Pattern '\d+\.\d+\.\d+' | Select-Object -First 1
if (-not $versionMatch) { Fail 'VERSION.txt 中找不到 x.y.z 版本号' }
$version = $versionMatch.Matches[0].Value
$tag = ($version -split '\.')[0..1] -join '.'

function Get-CsprojVersion([string]$path) {
    [xml]$xml = Get-Content -LiteralPath $path -Raw -Encoding UTF8
    $node = $xml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1
    if ($null -eq $node) { return '' }
    return ([string]$node).Trim()
}

$consoleProj = Join-Path $root 'UwfConsole\UwfConsole.csproj'
$setupProj = Join-Path $root 'UwfConsoleSetup\UwfConsoleSetup.csproj'
$required = @(
    $consoleProj,
    $setupProj,
    (Join-Path $root 'UwfConsole\Program.cs'),
    (Join-Path $root 'UwfConsole\MainForm.cs'),
    (Join-Path $root 'UwfConsole\app.manifest'),
    (Join-Path $root 'UwfConsoleSetup\Installer.cs'),
    (Join-Path $root 'UwfConsoleSetup\SetupForm.cs'),
    (Join-Path $root 'UwfConsoleSetup\app.manifest'),
    (Join-Path $root 'README.md'),
    (Join-Path $root 'LICENSE'),
    (Join-Path $root '编译指南.md'),
    (Join-Path $root '.github\workflows\build.yml')
)
foreach ($f in $required) {
    if (-not (Test-Path -LiteralPath $f)) { Fail "缺少必需文件：$f" }
}

$consoleVersion = Get-CsprojVersion $consoleProj
$setupVersion = Get-CsprojVersion $setupProj
if ($consoleVersion -ne $version) { Fail "UwfConsole.csproj 版本（$consoleVersion）与 VERSION.txt（$version）不一致" }
if ($setupVersion -ne $version) { Fail "UwfConsoleSetup.csproj 版本（$setupVersion）与 VERSION.txt（$version）不一致" }

Write-Host "== UWF 系统保护控制台 v$version =="
Write-Host "源码根目录：$root"
Write-Host "版本检查：VERSION.txt / UwfConsole / UwfConsoleSetup = $version"
if ($CheckOnly) {
    Write-Host 'CheckOnly 通过：版本号与必需文件完整。'
    exit 0
}

function Find-Dotnet {
    $candidates = New-Object System.Collections.Generic.List[string]
    if ($DotnetExe) { $candidates.Add($DotnetExe) }
    if ($env:DOTNET_EXE) { $candidates.Add($env:DOTNET_EXE) }
    $candidates.Add((Join-Path $root '_work\dotnet\dotnet.exe'))
    foreach ($c in $candidates) {
        if ($c -and (Test-Path -LiteralPath $c)) { return (Resolve-Path -LiteralPath $c).Path }
    }
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cmd) { return $cmd.Source }
    return $null
}

$dotnet = Find-Dotnet
if (-not $dotnet) { Fail '找不到 dotnet（需要 .NET 10 SDK，x64）。请安装 SDK，或用 -DotnetExe 指定 dotnet.exe 路径。' }
$sdkList = & $dotnet --list-sdks 2>&1
if ($LASTEXITCODE -ne 0 -or -not ($sdkList -match '(^|\s)10\.')) { Fail "找不到 .NET 10 SDK（当前 dotnet：$dotnet）" }

$buildDir = Join-Path $root '_build'
$tmpDir = Join-Path $buildDir 'tmp'
$setupOut = Join-Path $buildDir 'setup'
foreach ($d in @($buildDir, $tmpDir, $setupOut)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
$env:TEMP = $tmpDir
$env:TMP = $tmpDir
$env:DOTNET_CLI_HOME = Join-Path $buildDir 'cache\dotnet'
$env:NUGET_PACKAGES = Join-Path $buildDir 'cache\nuget'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_NOLOGO = '1'

function Invoke-Dotnet([string[]]$dotnetArgs, [string]$what) {
    Write-Host "== $what =="
    & $dotnet @dotnetArgs
    if ($LASTEXITCODE -ne 0) { Fail "$what 失败（退出码 $LASTEXITCODE）" }
}

$publishDir = Join-Path $root 'UwfConsole\publish'
if (Test-Path -LiteralPath $publishDir) { Remove-Item -LiteralPath $publishDir -Recurse -Force }

Invoke-Dotnet @(
    'publish', $consoleProj,
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    '-p:DebugType=none', '-p:DebugSymbols=false',
    '-o', $publishDir
) '发布主程序 UwfConsole'

$consoleExe = Join-Path $publishDir 'UwfConsole.exe'
if (-not (Test-Path -LiteralPath $consoleExe)) { Fail "主程序未生成：$consoleExe" }

Invoke-Dotnet @(
    'publish', $setupProj,
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    '-p:DebugType=none', '-p:DebugSymbols=false',
    '-o', $setupOut
) '发布安装器 UwfConsoleSetup'

$setupExe = Join-Path $setupOut 'UwfConsoleSetup.exe'
if (-not (Test-Path -LiteralPath $setupExe)) { Fail "安装器未生成：$setupExe" }

if (-not $OutputDir) { $OutputDir = Join-Path $root 'dist' }
elseif (-not [IO.Path]::IsPathRooted($OutputDir)) { $OutputDir = Join-Path $root $OutputDir }
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$outSetup = Join-Path $OutputDir ("UwfConsoleSetup-v{0}.exe" -f $tag)
$outConsole = Join-Path $OutputDir ("UwfConsole-v{0}.exe" -f $tag)
Copy-Item -LiteralPath $setupExe -Destination $outSetup -Force
Copy-Item -LiteralPath $consoleExe -Destination $outConsole -Force

Write-Host '== 构建完成 =='
foreach ($f in @($outSetup, $outConsole)) {
    $item = Get-Item -LiteralPath $f
    $hash = (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash
    Write-Host ("{0}  {1:N0} 字节  SHA256={2}" -f $item.FullName, $item.Length, $hash)
}

Remove-Item -LiteralPath $buildDir -Recurse -Force -ErrorAction SilentlyContinue