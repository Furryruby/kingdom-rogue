param([int]$Last = 30, [string]$Match = '')
# Usage: Log.ps1 -Last 40 -Match 'KingdomRogue'   读 BepInEx 日志（游戏运行时文件被锁，用 cmd type）
# 末尾总会检查：若有选卡/契约面板正在等待选择（游戏因此暂停），打印 !!! 警告——此时按 1-4 选卡，否则游戏一直暂停。
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "ResolveGameDir.ps1")
$log = Join-Path (Resolve-KingdomGameDir) "BepInEx\LogOutput.log"
$all = cmd /c "type `"$log`""
$lines = $all
if ($Match) { $lines = $lines | Select-String -Pattern $Match | ForEach-Object { $_.Line } }
$lines | Select-Object -Last $Last
$state = $all | Select-String -Pattern 'Contract pause: timeScale|Contract pause released|\[offer\] (OPEN|WAITING)' | Select-Object -Last 2 | ForEach-Object { $_.Line }
$lastPause = $all | Select-String -Pattern 'Contract pause: timeScale|Contract pause released' | Select-Object -Last 1 | ForEach-Object { $_.Line }
if ($lastPause -and $lastPause -match 'Contract pause: timeScale') {
    Write-Output "!!! 游戏正因选卡/契约/面板暂停，等待选择（按 1-4 选卡）。最近: $($state -join ' | ')"
}
