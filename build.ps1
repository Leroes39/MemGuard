param(
    [ValidateSet('All','App','Cli')]
    [string]$Target = 'All'
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw '未找到 .NET Framework 4.x 编译器 csc.exe' }
$dist = Join-Path $root 'dist\MemGuard'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$tools = Join-Path $dist 'tools'
New-Item -ItemType Directory -Force -Path $tools | Out-Null
$jvmAssets = Join-Path $root 'assets\jvm'
if (Test-Path -LiteralPath $jvmAssets) {
    $jvmOut = Join-Path $tools 'jvm'
    New-Item -ItemType Directory -Force -Path $jvmOut | Out-Null
    Copy-Item -Path (Join-Path $jvmAssets '*') -Destination $jvmOut -Force
}
# Keep the CLI in its own subfolder so nobody clicks it by accident next to MemGuard.exe.
$legacyCli = Join-Path $dist 'MemGuardCli.exe'
if (Test-Path -LiteralPath $legacyCli) { Remove-Item -LiteralPath $legacyCli -Force }

function Get-Sources([string]$dir) {
    $d = Join-Path $root $dir
    if (-not (Test-Path $d)) { return @() }
    return @(Get-ChildItem -Path $d -Filter '*.cs' -File | Sort-Object Name | ForEach-Object { $_.FullName })
}
function Invoke-Csc([string[]]$arguments, [string]$label) {
    Write-Host "==> 编译 $label"
    & $csc @arguments
    if ($LASTEXITCODE -ne 0) { throw "编译 $label 失败（exit $LASTEXITCODE）" }
}
$core = Get-Sources 'src\Core'
if ($core.Count -eq 0) { throw 'src\Core 没有源文件' }
$common = @('/nologo', '/optimize+', '/codepage:65001', '/utf8output', '/platform:anycpu', '/warn:4')

if ($Target -eq 'All' -or $Target -eq 'App') {
    $app = Get-Sources 'src\App'
    if ($app.Count -eq 0) { throw 'src\App 没有源文件' }
    $outApp = '/out:' + (Join-Path $dist 'MemGuard.exe')
    $a = @() + $common + @('/target:winexe', $outApp)
    $manifest = Join-Path $root 'src\App\app.manifest'
    if (Test-Path $manifest) { $a += ('/win32manifest:' + $manifest) }
    $icon = Join-Path $root 'assets\memguard.ico'
    if (Test-Path $icon) { $a += ('/win32icon:' + $icon) }
    $a += '/r:System.dll'; $a += '/r:System.Core.dll'; $a += '/r:System.Drawing.dll'
    $a += '/r:System.Windows.Forms.dll'; $a += '/r:System.Web.Extensions.dll'; $a += '/r:System.Security.dll'; $a += '/r:System.Management.dll'
    $a += $core; $a += $app
    Invoke-Csc $a 'MemGuard.exe（界面版）'
}
if ($Target -eq 'All' -or $Target -eq 'Cli') {
    $cli = Get-Sources 'src\Cli'
    if ($cli.Count -eq 0) { throw 'src\Cli 没有源文件' }
    $outCli = '/out:' + (Join-Path $tools 'MemGuardCli.exe')
    $a = @() + $common + @('/target:exe', $outCli)
    $a += '/r:System.dll'; $a += '/r:System.Core.dll'; $a += '/r:System.Web.Extensions.dll'; $a += '/r:System.Security.dll'; $a += '/r:System.Management.dll'
    $a += $core; $a += $cli
    Invoke-Csc $a 'MemGuardCli.exe（命令行版）'
}
Write-Host "构建完成，输出目录：$dist（命令行工具在 tools\ 子文件夹）"
Get-ChildItem $dist -Recurse -Filter '*.exe' | ForEach-Object { [pscustomobject]@{ Path = $_.FullName.Substring($dist.Length + 1); Length = $_.Length; LastWriteTime = $_.LastWriteTime } } | Format-Table -AutoSize
