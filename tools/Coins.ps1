param([int]$Times = 1)
# Usage: Coins.ps1 4   每次 Ctrl+Shift+F9 = +50 金币
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
for ($i = 0; $i -lt $Times; $i++) { & "$here\Key.ps1" ctrl+shift+F9 -GapMs 700 }
