param([string]$Name='承影设计库')
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Split-Path $PSScriptRoot)).ProviderPath
$icon=Join-Path $root '桌面图标\承影设计库.ico'
$desktop=[Environment]::GetFolderPath('Desktop')
$target=Join-Path $root '承影设计库.exe'
$legacy=Join-Path $root '启动设计库.cmd'
if(-not (Test-Path -LiteralPath $icon -PathType Leaf) -or -not (Test-Path -LiteralPath $target -PathType Leaf)){throw '缺少图标或启动入口'}
if($Name -notmatch '^[\p{L}\d_ -]{1,60}$'){throw '快捷方式名无效'}
$path=Join-Path $desktop ($Name+'.lnk')
$shell=New-Object -ComObject WScript.Shell
$link=$shell.CreateShortcut($path)
if((Test-Path -LiteralPath $path) -and ($link.TargetPath -notin @($target,$legacy) -or $link.Arguments)){throw '存在其他同名快捷方式，已保留'}
$link.TargetPath=$target
$link.Arguments=''
$link.WorkingDirectory=$root
$link.WindowStyle=1
$link.IconLocation=$icon+',0'
$link.Description='承影设计库 · 组件、应用与创意'
$link.Save()
$check=$shell.CreateShortcut($path)
if($check.TargetPath -ne $target -or $check.WorkingDirectory -ne $root -or -not $check.IconLocation.StartsWith($icon)){throw '桌面快捷方式未正确写入'}
[pscustomobject]@{快捷方式=$path;目标=$check.TargetPath;图标=$check.IconLocation;工作目录=$check.WorkingDirectory;窗口模式=$check.WindowStyle} | Format-List
