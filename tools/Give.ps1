param([Parameter(Mandatory)][string]$Cards, [int]$WaitMs = 2500, [switch]$NoDraft)
# Usage: Give.ps1 "voy_fleet,voy_supply"  逐张给卡：每张卡 F8(加一次抽卡) -> 写 cfg OfferCards -> F9 -> 按 1 选中。游戏需在前台。
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
foreach ($c in $Cards.Split(',')) {
    $c = $c.Trim()
    if (-not $c) { continue }
    & "$here\Cfg.ps1" -Key OfferCards -Value $c | Out-Null
    if (-not $NoDraft) { & "$here\Key.ps1" F8 -GapMs 600 }
    & "$here\Key.ps1" F9 -GapMs 800
    Start-Sleep -Milliseconds $WaitMs
    & "$here\Key.ps1" 1 -GapMs 800
    Start-Sleep -Milliseconds 1200
    "gave $c"
}

