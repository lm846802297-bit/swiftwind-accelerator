# 花意加速器 Windows 构建脚本
# 依赖：VS BuildTools 自带的 Roslyn csc + .NET Framework 4.8（系统自带），不需要 dotnet SDK / NuGet。
# 用法：powershell -ExecutionPolicy Bypass -File build.ps1

param(
    [switch]$SkipSelfTest
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root 'src'
$assets = Join-Path $root 'assets'
$build = Join-Path $root 'build'
$tools = Join-Path $build 'tools'

$csc = 'C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
if (!(Test-Path $csc)) {
    $csc = Get-ChildItem 'C:\Program Files*\Microsoft Visual Studio\*\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe' -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
}
if (!$csc -or !(Test-Path $csc)) { throw '找不到 Roslyn csc.exe，请安装 Visual Studio Build Tools。' }

$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path "$fw\System.dll")) { throw '找不到 .NET Framework 4.x 运行时。' }

$refs = @(
    "$fw\System.dll",
    "$fw\System.Core.dll",
    "$fw\System.Drawing.dll",
    "$fw\System.Windows.Forms.dll",
    "$fw\System.ServiceProcess.dll",
    "$fw\System.IO.Compression.dll",
    "$fw\System.IO.Compression.FileSystem.dll"
) | ForEach-Object { "/r:$_" }

New-Item -ItemType Directory -Force -Path $build | Out-Null

# 1) 自检程序（密码学 / 注册 / 体检）
if (!$SkipSelfTest) {
    $selfFiles = Get-ChildItem -Path $src -Recurse -Filter *.cs |
        Where-Object { $_.Name -ne 'Program.cs' -and $_.Name -ne 'CryptoDebug.cs' -and $_.Directory.Name -ne 'Ui' } |
        ForEach-Object { $_.FullName }
    if (!(Test-Path "$assets\app.ico")) { Write-Warning '缺少 assets\app.ico，跳过图标。' }
    & $csc /nologo /target:exe /platform:anycpu /main:Huayi.SelfTest /out:"$build\selftest.exe" `
        @refs /resource:"$assets\foreign_ipv4.txt,ForeignIpv4.txt" $selfFiles
    if ($LASTEXITCODE -ne 0) { throw '自检程序编译失败。' }
}

# 2) 主程序
$appFiles = Get-ChildItem -Path $src -Recurse -Filter *.cs |
    Where-Object { $_.Name -ne 'SelfTest.cs' -and $_.Name -ne 'CryptoDebug.cs' } |
    ForEach-Object { $_.FullName }

$iconArgs = @()
if (Test-Path "$assets\app.ico") { $iconArgs += "/win32icon:$assets\app.ico" }
$manifestArgs = @()
if (Test-Path "$src\app.manifest") { $manifestArgs += "/win32manifest:$src\app.manifest" }

& $csc /nologo /target:winexe /platform:anycpu /main:Huayi.Program /out:"$build\HuayiAccelerator.exe" `
    @refs @iconArgs @manifestArgs /resource:"$assets\foreign_ipv4.txt,ForeignIpv4.txt" $appFiles
if ($LASTEXITCODE -ne 0) { throw '主程序编译失败。' }

Get-Item "$build\HuayiAccelerator.exe" | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
Write-Host ''
Write-Host ('构建完成 -> ' + "$build\HuayiAccelerator.exe") -ForegroundColor Green
Write-Host '首次连接前请：1) 设置页点「安装内核」（mihomo + 免费线路）；2) 回首页点圆钮即可连（免费线路免管理员，订阅线路才需提权）。'
