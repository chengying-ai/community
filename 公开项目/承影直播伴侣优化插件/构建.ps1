# Windows PowerShell 5.1 或 PowerShell 7。仅使用系统自带的 .NET Framework 编译器。
[CmdletBinding()]
param([switch]$Test,[switch]$CoreOnly,[switch]$SkipMedia,[string]$ToolDirectory,[string]$OutputDirectory)
$ErrorActionPreference='Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw '请在 Windows x64 上启用 .NET Framework 4.8。' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '构建结果' }
$destination = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$options = @('/nologo','/optimize+','/warn:4','/platform:x64','/codepage:65001','/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.Windows.Forms.dll','/r:System.Xaml.dll','/r:System.Xml.dll')
foreach ($name in 'WindowsBase','PresentationCore','PresentationFramework') {
    $options += "/r:$framework\WPF\$name.dll"
}
$core = @(Get-ChildItem -LiteralPath "$PSScriptRoot\核心" -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
$ui = @(Get-ChildItem -LiteralPath "$PSScriptRoot\界面" -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
$resources = @("/resource:$PSScriptRoot\界面\承影标志.png,logo.png","/win32icon:$PSScriptRoot\界面\承影.ico")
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
