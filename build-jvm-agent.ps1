# Build MemGuardJvmAgent.jar from src\JvmAgent (optional; requires JDK 8+)
param([string]$Jdk = '')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if (-not $Jdk -and $env:JAVA_HOME) { $Jdk = $env:JAVA_HOME }
$javac = $null; $jarExe = $null
if ($Jdk) { $javac = Join-Path $Jdk 'bin\javac.exe'; $jarExe = Join-Path $Jdk 'bin\jar.exe' }
if (-not $javac -or -not (Test-Path -LiteralPath $javac)) { $c = Get-Command javac.exe -ErrorAction SilentlyContinue; if ($c) { $javac = $c.Source; $jarExe = (Join-Path (Split-Path $javac -Parent) 'jar.exe') } }
if (-not $javac -or -not (Test-Path -LiteralPath $javac)) { throw '未找到 JDK 的 javac；请安装 JDK 8+ 并设置 JAVA_HOME / PATH，或传入 -Jdk <JDK目录>' }
if (-not $jarExe -or -not (Test-Path -LiteralPath $jarExe)) { throw '未找到 JDK 的 jar.exe' }
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('MemGuardJvmAgentBuild-' + [Guid]::NewGuid().ToString('N'))
$classes = Join-Path $temp 'classes'
New-Item -ItemType Directory -Force -Path $classes | Out-Null
try {
    & $javac --release 8 -encoding UTF-8 -d $classes (Join-Path $root 'src\JvmAgent\memguard\jvm\Agent.java') 2>$null
    if ($LASTEXITCODE -ne 0) { & $javac -source 8 -target 8 -encoding UTF-8 -d $classes (Join-Path $root 'src\JvmAgent\memguard\jvm\Agent.java') }
    if ($LASTEXITCODE -ne 0) { throw 'javac 编译失败' }
    $mf = Join-Path $temp 'MANIFEST.MF'
    @('Manifest-Version: 1.0','Premain-Class: memguard.jvm.Agent','Agent-Class: memguard.jvm.Agent','Can-Redefine-Classes: false','Can-Retransform-Classes: false','') | Set-Content -LiteralPath $mf -Encoding ASCII
    $assets = Join-Path $root 'assets\jvm'
    New-Item -ItemType Directory -Force -Path $assets | Out-Null
    & $jarExe cfm (Join-Path $assets 'MemGuardJvmAgent.jar') $mf -C $classes .
    if ($LASTEXITCODE -ne 0) { throw 'jar 打包失败' }
    Write-Host ('已构建：' + (Join-Path $assets 'MemGuardJvmAgent.jar'))
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
}
