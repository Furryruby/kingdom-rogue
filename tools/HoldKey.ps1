param(
    [ValidateSet('left', 'right', 'up', 'down')][string]$Key = 'left',
    [int]$Ms = 1500
)

$focus = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "Focus.ps1"
& $focus | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Error "game window not focused, keys not sent"; exit 1 }

Add-Type -Namespace Win32 -Name Kbd -MemberDefinition @'
[DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
'@

# Arrow keys (extended) are often dropped by the game; WASD is reliable.
$map = @{ left = @(0x41, 0x1E); up = @(0x57, 0x11); right = @(0x44, 0x20); down = @(0x53, 0x1F) }
$vk, $scan = $map[$Key]
$KEYUP = 0x2
[Win32.Kbd]::keybd_event($vk, $scan, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds $Ms
[Win32.Kbd]::keybd_event($vk, $scan, $KEYUP, [UIntPtr]::Zero)
