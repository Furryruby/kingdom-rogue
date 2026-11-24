param([string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Kingdom Two Crowns")
# Prints the same versions as docs/环境与版本.md so a new machine can be compared against it.

function Try-Run($label, [scriptblock]$cmd) {
    try { "{0}: {1}" -f $label, ((& $cmd) -join ' ') } catch { "{0}: (missing)" -f $label }
}

"== System"
(Get-CimInstance Win32_OperatingSystem | ForEach-Object { "OS: $($_.Caption) $($_.Version) $($_.OSArchitecture)" })
"PowerShell: $($PSVersionTable.PSVersion)"
Try-Run ".NET SDKs" { dotnet --list-sdks }
Try-Run "git" { git --version }
Try-Run "git proxy" { git config --global --get http.proxy }
$gh = Get-Command gh -ErrorAction SilentlyContinue
if (-not $gh -and (Test-Path "C:\Program Files\GitHub CLI\gh.exe")) { $gh = "C:\Program Files\GitHub CLI\gh.exe" }
if ($gh) { "gh: $((& $gh --version)[0])" } else { "gh: (missing)" }

"== Game ($GameDir)"
if (-not (Test-Path $GameDir)) { "Game directory not found"; return }
"Unity: $((Get-Item "$GameDir\KingdomTwoCrowns.exe").VersionInfo.ProductVersion)"
$manifest = Join-Path (Split-Path (Split-Path $GameDir)) "appmanifest_701160.acf"
if (Test-Path $manifest) { Select-String -Path $manifest -Pattern '"buildid"' | Select-Object -First 1 | ForEach-Object { "Steam " + $_.Line.Trim() } }

"== BepInEx"
$core = Join-Path $GameDir "BepInEx\core"
if (Test-Path $core) {
    Get-ChildItem "$core\*.dll" | Where-Object Name -match '^(BepInEx\.Core|BepInEx\.Unity\.IL2CPP|0Harmony|Il2CppInterop\.Runtime)\.dll$' |
        ForEach-Object { "{0}: {1}" -f $_.Name, $_.VersionInfo.ProductVersion }
} else { "BepInEx\core missing" }
"interop generated: $(Test-Path (Join-Path $GameDir 'BepInEx\interop\Assembly-CSharp.dll'))"

"== Plugins"
Get-ChildItem (Join-Path $GameDir "BepInEx\plugins") -Recurse -Filter *.dll -ErrorAction SilentlyContinue |
    ForEach-Object { "{0} {1}" -f $_.FullName.Substring($GameDir.Length), $_.VersionInfo.FileVersion }
