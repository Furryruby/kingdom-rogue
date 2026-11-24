param([int]$X, [int]$Y, [switch]$Right, [int]$HoldMs = 80)
# Usage: Click.ps1 -X 297 -Y 559   (X/Y = 游戏窗口逻辑坐标 1707x1067；截图画布坐标 (cx,cy) 换算: X=(cx-56)*1.271, Y=cy*1.271)
& (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "Focus.ps1") | Out-Null
$ns = "C" + [guid]::NewGuid().ToString("N")
Add-Type -Namespace $ns -Name M -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f,int x,int y,uint d,System.UIntPtr e);'
$t = "$ns.M" -as [type]
$t::SetCursorPos($X, $Y) | Out-Null; Start-Sleep -Milliseconds 150
$down = if ($Right) { 8 } else { 2 }; $up = if ($Right) { 16 } else { 4 }
$t::mouse_event($down, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds $HoldMs; $t::mouse_event($up, 0, 0, 0, [UIntPtr]::Zero)

