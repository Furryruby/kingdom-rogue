param([Parameter(Mandatory)][string[]]$Combo, [int]$GapMs = 400)
# Usage: Key.ps1 F9 1 ctrl+shift+F11
$ns = "K" + [guid]::NewGuid().ToString("N")
Add-Type -Namespace $ns -Name N -MemberDefinition '[DllImport("user32.dll")] public static extern void keybd_event(byte b, byte s, uint f, System.UIntPtr e);'
$t = "$ns.N" -as [type]
$map = @{ ctrl = 0x11; shift = 0x10; alt = 0x12; esc = 0x1B; enter = 0x0D; space = 0x20 }
foreach ($c in $Combo) {
    $vks = foreach ($p in $c.Split('+')) {
        $k = $p.ToLower()
        if ($map.ContainsKey($k)) { $map[$k] }
        elseif ($k -match '^f(\d+)$') { 0x6F + [int]$Matches[1] }
        elseif ($k.Length -eq 1) { [int][char]$k.ToUpper() }
        else { throw "Unknown key $p" }
    }
    foreach ($v in $vks) { $t::keybd_event([byte]$v, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40 }
    Start-Sleep -Milliseconds 60
    [array]::Reverse($vks)
    foreach ($v in $vks) { $t::keybd_event([byte]$v, 0, 2, [UIntPtr]::Zero); Start-Sleep -Milliseconds 30 }
    Start-Sleep -Milliseconds $GapMs
}
