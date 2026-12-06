function Resolve-KingdomGameDir {
    param([string]$Explicit = "")
    $candidates = New-Object System.Collections.Generic.List[string]
    if ($Explicit) { [void]$candidates.Add($Explicit) }
    if ($env:KINGDOM_GAMEDIR) { [void]$candidates.Add($env:KINGDOM_GAMEDIR) }
    $pf86 = ${env:ProgramFiles(x86)}
    $pf = $env:ProgramFiles
    if ($pf86) { [void]$candidates.Add((Join-Path $pf86 "Steam\steamapps\common\Kingdom Two Crowns")) }
    if ($pf) { [void]$candidates.Add((Join-Path $pf "Steam\steamapps\common\Kingdom Two Crowns")) }
    foreach ($drive in @("C", "D", "E", "F")) {
        [void]$candidates.Add("${drive}:\SteamLibrary\steamapps\common\Kingdom Two Crowns")
        [void]$candidates.Add("${drive}:\Steam\steamapps\common\Kingdom Two Crowns")
    }
    foreach ($c in $candidates) {
        if ($c -and (Test-Path -LiteralPath (Join-Path $c "KingdomTwoCrowns.exe"))) {
            return (Resolve-Path -LiteralPath $c).Path
        }
    }
    throw "Kingdom Two Crowns not found. Set KINGDOM_GAMEDIR or pass -GameDir."
}
