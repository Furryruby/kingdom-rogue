param([Parameter(Mandatory)][string]$Until, [int]$TimeoutSec = 300, [string]$PickKey = '1', [int]$PollMs = 1500)
# Usage: Auto.ps1 -Until 'Dawn 3$'   轮询日志直到出现匹配行；期间每当出现 "Contract pause: timeScale 1 -> 0"（抽卡/契约暂停）就按 PickKey 选第一项。
# 返回 0=匹配成功 1=超时。游戏需在前台（Key.ps1 会调用 Focus.ps1）。
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "ResolveGameDir.ps1")
$log = Join-Path (Resolve-KingdomGameDir) "BepInEx\LogOutput.log"
$start = (cmd /c "type `"$log`"").Count
$t0 = Get-Date
$lastPick = 0
while (((Get-Date) - $t0).TotalSeconds -lt $TimeoutSec) {
    $l = cmd /c "type `"$log`""
    $new = $l[$start..($l.Count - 1)]
    $m = $new | Select-String -Pattern $Until | Select-Object -First 1
    if ($m) { "matched: $($m.Line)"; exit 0 }
    $p = ($new | Select-String -Pattern 'Contract pause: timeScale 1 -> 0').Count
    $r = ($new | Select-String -Pattern 'Contract pause released').Count
    if ($p -gt $r) {
        & "$here\Key.ps1" -Combo $PickKey -GapMs 600 | Out-Null
        Start-Sleep -Milliseconds 2500
        continue
    }
    Start-Sleep -Milliseconds $PollMs
}
"timeout"; exit 1


