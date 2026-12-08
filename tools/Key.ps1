param([Parameter(Mandatory)][string[]]$Combo, [int]$GapMs = 400)
# Usage: Key.ps1 F9 1 ctrl+shift+F11
$focus = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "Focus.ps1"
& $focus | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Error "game window not focused, keys not sent"; exit 1 }
$ns = "K" + [guid]::NewGuid().ToString("N")
Add-Type -Namespace $ns -Name N -MemberDefinition '[DllImport("user32.dll")] public static extern void keybd_event(byte b, byte s, uint f, System.UIntPtr e); [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint c, uint t);'
$t = "$ns.N" -as [type]
$map = @{ ctrl = 0x11; shift = 0x10; alt = 0x12; esc = 0x1B; tab = 0x09; backspace = 0x08; enter = 0x0D; space = 0x20; left = 0x25; up = 0x26; right = 0x27; down = 0x28; insert = 0x2D; delete = 0x2E }
foreach ($c in $Combo) {
    $vks = foreach ($p in $c.Split('+')) {
        $k = $p.ToLower()
        if ($map.ContainsKey($k)) { $map[$k] }
        elseif ($k -match '^f(\d+)$') { 0x6F + [int]$Matches[1] }
        elseif ($k.Length -eq 1) { [int][char]$k.ToUpper() }
        else { throw "Unknown key $p" }
    }
    foreach ($v in $vks) { $ext = if ($v -ge 0x25 -and $v -le 0x28) { 1 } else { 0 }; $t::keybd_event([byte]$v, [byte]$t::MapVirtualKey([uint32]$v, 0), $ext, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40 }
    Start-Sleep -Milliseconds 60
    [array]::Reverse($vks)
    foreach ($v in $vks) { $ext = if ($v -ge 0x25 -and $v -le 0x28) { 1 } else { 0 }; $t::keybd_event([byte]$v, [byte]$t::MapVirtualKey([uint32]$v, 0), (2 -bor $ext), [UIntPtr]::Zero); Start-Sleep -Milliseconds 30 }
    Start-Sleep -Milliseconds $GapMs
}


