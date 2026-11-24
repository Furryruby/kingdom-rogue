param([int]$Last = 30, [string]$Match = '')
# Usage: Log.ps1 -Last 40 -Match 'KingdomRogue'   读 BepInEx 日志（游戏运行时文件被锁，用 cmd type）
$log = "D:\SteamLibrary\steamapps\common\Kingdom Two Crowns\BepInEx\LogOutput.log"
$lines = cmd /c "type `"$log`""
if ($Match) { $lines = $lines | Select-String -Pattern $Match | ForEach-Object { $_.Line } }
$lines | Select-Object -Last $Last
