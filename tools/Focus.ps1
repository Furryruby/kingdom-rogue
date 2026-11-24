# Usage: Focus.ps1   把《王国：两位君主》游戏窗口（UnityWndClass）切到前台；成功返回 0，失败返回 1。
# 发键脚本（Key.ps1 / HoldKey.ps1）会先调用它，避免按键打到 Cursor 等别的窗口。
$ns = "F" + [guid]::NewGuid().ToString("N")
Add-Type -Namespace $ns -Name W -MemberDefinition @'
delegate bool EnumProc(IntPtr h, IntPtr l);
[DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
[DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
[DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
[DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] static extern void keybd_event(byte b, byte s, uint f, UIntPtr e);
public static IntPtr Find(uint pid) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => {
        uint p; GetWindowThreadProcessId(h, out p);
        if (p == pid && IsWindowVisible(h)) {
            var sb = new System.Text.StringBuilder(256); GetClassName(h, sb, 256);
            if (sb.ToString() == "UnityWndClass") { found = h; return false; }
        }
        return true; }, IntPtr.Zero);
    return found;
}
public static bool Activate(IntPtr h) {
    if (IsIconic(h)) ShowWindow(h, 9);
    keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); // Alt 轻点，放宽前台限制
    SetForegroundWindow(h);
    System.Threading.Thread.Sleep(250);
    return GetForegroundWindow() == h;
}
'@
$t = "$ns.W" -as [type]
$proc = Get-Process KingdomTwoCrowns -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $proc) { Write-Output "game not running"; exit 1 }
$h = $t::Find([uint32]$proc.Id)
if ($h -eq [IntPtr]::Zero) { Write-Output "game window not found"; exit 1 }
if ($t::Activate($h)) { exit 0 }
Start-Sleep -Milliseconds 300
if ($t::Activate($h)) { exit 0 }
Write-Output "could not focus game window"
exit 1


