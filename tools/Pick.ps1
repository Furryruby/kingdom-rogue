param([Parameter(Mandatory)][string[]]$Ids, [int]$GapMs = 500)
# Usage: Pick.ps1 eco_tax,eco_tax,eco_guild   依次用 F9（OfferCards）把每张卡放进选项并按 1 选中（需 DebugHotkeys=true，游戏在前台）
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
foreach ($id in $Ids) {
    & "$here\Cfg.ps1" OfferCards $id | Out-Null
    Start-Sleep -Milliseconds 700   # BepInEx 文件监视重新读 cfg
    & "$here\Key.ps1" -Combo F9 -GapMs 600 | Out-Null
    & "$here\Key.ps1" -Combo 1 -GapMs $GapMs | Out-Null
}
