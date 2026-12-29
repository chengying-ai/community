# Windows PowerShell 5.1 或 PowerShell 7。控制台使用 .NET Framework，可选 LLVM-MinGW 构建原生托盘。
[CmdletBinding()]
param([switch]$Test,[string]$NativeBin,[switch]$CoreOnly,[switch]$SkipMedia,[string]$ToolDirectory,[string]$OutputDirectory)
$ErrorActionPreference='Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw '请在 Windows x64 上启用 .NET Framework 4.8。' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '构建结果' }
$destination = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$options = @('/nologo','/optimize+','/warn:4','/platform:x64','/codepage:65001','/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Management.dll','/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.Windows.Forms.dll','/r:System.Xaml.dll','/r:System.Xml.dll')
foreach ($name in 'WindowsBase','PresentationCore','PresentationFramework') {
    $options += "/r:$framework\WPF\$name.dll"
}
$core = @(Get-ChildItem -LiteralPath "$PSScriptRoot\核心" -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
$ui = @(Get-ChildItem -LiteralPath "$PSScriptRoot\界面" -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
$resources = @("/resource:$PSScriptRoot\界面\承影标志.png,logo.png","/win32icon:$PSScriptRoot\界面\承影.ico")
if (!$CoreOnly -and $NativeBin) {
    # 可选的独立 Win32 托盘。校验值编入主程序，防止用错配套文件。
    $compilerC=Join-Path $NativeBin 'clang.exe'
    $rcCompiler=Join-Path $NativeBin 'windres.exe'
    $tray=Join-Path $destination '承影轻量托盘.exe'
    $stamp=Join-Path $destination '托盘摘要.txt'
    $native=Join-Path $PSScriptRoot '轻量实验'
    $resource=Join-Path $destination '托盘图标.res'
    & $rcCompiler '--codepage=65001' '-O' 'res' '-I' "$PSScriptRoot\界面" '-i' "$native\图标.rc" '-o' $resource
    if ($LASTEXITCODE -ne 0) {throw '无法编译托盘图标。'}
    & $compilerC '-std=c11' '-Wall' '-Wextra' '-Werror' '-Os' '-s' '-municode' '-mwindows' "$native\托盘入口.c" $resource '-lshell32' '-luser32' '-o' $tray
    if ($LASTEXITCODE -ne 0) {throw '轻量托盘编译失败，请把 NativeBin 指向 x64 LLVM-MinGW 的 bin 目录。'}
    [IO.File]::WriteAllText($stamp,(Get-FileHash -LiteralPath $tray -Algorithm SHA256).Hash)
    $resources+="/resource:$stamp,tray.sha256"
}
if ($Test) {
    $tests = @(Get-ChildItem -LiteralPath "$PSScriptRoot\测试" -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
    $tester = Join-Path $destination '离线验证.exe'
    $program = @()
    if (!$CoreOnly) { $program += '/define:WITH_UI'; $program += $ui; $program += $resources }
    & $compiler @options '/target:exe' '/main:Chengying.Tests.TestEntry' "/out:$tester" @core @program @tests
    if ($LASTEXITCODE -ne 0) { throw '离线验证编译失败。' }
    if (!$ToolDirectory) { $ToolDirectory = '-' }
    & $tester $destination $ToolDirectory "$SkipMedia"
    if ($LASTEXITCODE -ne 0) { throw '离线验证失败。' }
}
if ($CoreOnly) {
    if (!$Test) {
        & $compiler @options '/target:library' "/out:$destination\承影核心.dll" @core
        if ($LASTEXITCODE -ne 0) { throw '核心编译失败。' }
    }
    return
}
$output = Join-Path $destination '承影直播伴侣优化插件.exe'
& $compiler @options '/target:winexe' '/main:Chengying.AppEntry' "/out:$output" @resources @core @ui
if ($LASTEXITCODE -ne 0) { throw '构建失败。' }
Write-Output "构建完成 $output"
