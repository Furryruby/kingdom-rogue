param([Parameter(Mandatory)][string]$Key, [Parameter(Mandatory)][AllowEmptyString()][string]$Value)
# Usage: Cfg.ps1 OfferCards "eco_hermes,voy_fleet"   (改 cfg 里的一项，不带 BOM，游戏运行中也能改)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "ResolveGameDir.ps1")
$cfg = Join-Path (Resolve-KingdomGameDir) "BepInEx\config\com.mod.kingdomrogue.cfg"
$lines = [IO.File]::ReadAllLines($cfg)
$hit = $false
for ($i = 0; $i -lt $lines.Length; $i++) {
    if ($lines[$i] -match "^$([regex]::Escape($Key))\s*=") { $lines[$i] = "$Key = $Value"; $hit = $true }
}
if (-not $hit) { throw "key $Key not found" }
[IO.File]::WriteAllLines($cfg, $lines, (New-Object Text.UTF8Encoding($false)))
"$Key = $Value"
