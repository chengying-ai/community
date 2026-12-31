param([string]$Action='build',[string]$Tools=$env:DESIGN_TOOLCHAIN,[switch]$BuildOnly)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
if(-not $Tools){
    $Tools=Join-Path $root '本地工具链'
}
$bin=Join-Path $Tools 'rustup\toolchains\stable-x86_64-pc-windows-msvc\bin'
if(Test-Path -LiteralPath "$bin\cargo.exe"){
    $env:Path="$bin;"+$env:Path
}
$env:CARGO_HOME=Join-Path $root '核心引擎\依赖缓存'
$env:CARGO_HTTP_MULTIPLEXING='false'
$env:CARGO_HTTP_TIMEOUT='60'
$env:CARGO_BUILD_JOBS='8'
$env:CARGO_NET_RETRY='3'
$env:TEMP=Join-Path $root '核心引擎\target\临时'
$env:TMP=$env:TEMP
New-Item -ItemType Directory -Path $env:TEMP -Force | Out-Null
$vc=Join-Path $Tools 'MSVC\VC\Auxiliary\Build\vcvars64.bat'
if((Test-Path -LiteralPath $vc) -and ($Action -ne 'fetch')){
    $values=& cmd.exe /d /s /c ('""'+$vc+'" >nul && set"')
    if($LASTEXITCODE){throw '无法初始化 MSVC'}
    foreach($line in $values){
        $pair=$line -split '=',2
        if($pair.Count -eq 2 -and $pair[0] -match '^(Path|INCLUDE|LIB|LIBPATH|VC.*|VS.*|WindowsSDK.*|UniversalCRT.*|UCRT.*|DevEnvDir|ExtensionSdkDir|Framework.*|NETFXSDKDir|__VSCMD.*)$'){
            [Environment]::SetEnvironmentVariable($pair[0],$pair[1],'Process')
        }
    }
}
Push-Location (Join-Path $root '核心引擎')
try {
    if($Action -eq 'fetch'){cargo fetch --locked --target x86_64-pc-windows-msvc}
    else {cargo $Action --release --offline --locked}
    if($LASTEXITCODE){throw "cargo $Action 失败"}
    if($Action -eq 'build' -and -not $BuildOnly){
        $files=@{'设计库.exe'='design-library.exe';'承影设计库.exe'='design-library-desktop.exe'}
        foreach($dst in $files.Keys){
            $path=Join-Path $root $dst
            if(Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($dst)) -ErrorAction SilentlyContinue | Where-Object {$_.Path -eq $path}){throw "请先关闭 $path 后再安装，或使用 -BuildOnly 仅编译。"}
        }
        foreach($dst in $files.Keys){Copy-Item -LiteralPath (Join-Path 'target\release' $files[$dst]) -Destination (Join-Path $root $dst) -Force}
    }
}finally{Pop-Location}
