# 打 KingdomRogue 发布包（K32）：发布构建 + BepInEx be.793（补丁版 Cpp2IL）+ 说明文档 -> release\KingdomRogue_v<ver>\ 与 .zip
# 用法：powershell -ExecutionPolicy Bypass -File tools\MakeRelease.ps1 [-Version 0.2.0] [-GameDir "<游戏目录>"] [-SkipBuild]
# 本文件需保存为 UTF-8 带 BOM（Windows PowerShell 5.1 才能正确读中文路径）。
param(
    [string]$Version,
    [string]$GameDir = "",
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$src = Join-Path $repo "src"
$fix = Join-Path $repo "tools\bepinex-fix"
$docs = Join-Path $repo "docs"
. (Join-Path $PSScriptRoot "ResolveGameDir.ps1")
if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = Resolve-KingdomGameDir }

if (-not $Version) {
    $m = Select-String -Path (Join-Path $src "Plugin.cs") -Pattern 'const string Version = "([^"]+)"' | Select-Object -First 1
    if (-not $m) { throw "Plugin.cs 里找不到 Version" }
    $Version = $m.Matches[0].Groups[1].Value
}
if (-not (Test-Path (Join-Path $GameDir "BepInEx\core"))) { throw "游戏目录里没有 BepInEx\core：$GameDir" }

$name = "KingdomRogue_v$Version"
$releaseRoot = Join-Path $repo "release"
$out = Join-Path $releaseRoot $name
$zip = Join-Path $releaseRoot "$name.zip"
Write-Host "== KingdomRogue release $Version"
Write-Host "   game dir: $GameDir"

# ---------- 1. 发布构建 ----------
$dll = Join-Path $src "bin\RogueRelease\net6.0\KingdomRogue.dll"
if (-not $SkipBuild) {
    $dotnet = "dotnet"
    $userDotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
    if (-not ((& dotnet --list-sdks 2>$null) -match '\d')) {
        if (Test-Path $userDotnet) { $dotnet = $userDotnet } else { throw "找不到 .NET SDK" }
    }
    Write-Host "== build (-p:RogueRelease=true) with $dotnet"
    & $dotnet build (Join-Path $src "KingdomRogue.csproj") -c Release -p:RogueRelease=true "-p:GameDir=$GameDir" -nologo -v:q
    if ($LASTEXITCODE -ne 0) { throw "构建失败（exit $LASTEXITCODE）" }
}
if (-not (Test-Path $dll)) { throw "找不到发布构建产物：$dll" }
# 发布构建里才有这个字符串（Plugin.BindDebugCore 的 ROGUE_RELEASE 分支），防止把调试版打进包
$bytes = [IO.File]::ReadAllBytes($dll)
$marker = "KingdomRogue_release_debug.cfg"
$isRelease = [Text.Encoding]::Unicode.GetString($bytes).Contains($marker) -or [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1).Contains($marker)
if (-not $isRelease) { throw "$dll 不是发布构建（没有 ROGUE_RELEASE）" }

# ---------- 2. 组装目录 ----------
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }
New-Item -ItemType Directory -Force $out | Out-Null

function Copy-Into([string]$from, [string]$rel) {
    $dest = Join-Path $out $rel
    New-Item -ItemType Directory -Force (Split-Path -Parent $dest) | Out-Null
    Copy-Item -LiteralPath $from -Destination $dest -Recurse -Force
}

Write-Host "== BepInEx (be.793) from game dir"
foreach ($f in "winhttp.dll", "doorstop_config.ini", ".doorstop_version") {
    $p = Join-Path $GameDir $f
    if (-not (Test-Path -LiteralPath $p)) { throw "游戏目录缺少 $f" }
    Copy-Into $p $f
}
Copy-Into (Join-Path $GameDir "dotnet") "dotnet"
Copy-Into (Join-Path $GameDir "BepInEx\core") "BepInEx\core"
Copy-Into (Join-Path $GameDir "BepInEx\unity-libs") "BepInEx\unity-libs"

# 补丁版 Cpp2IL：哈希比对，不一致就用仓库里的覆盖
foreach ($f in "Cpp2IL.Core.dll", "LibCpp2IL.dll") {
    $want = (Get-FileHash (Join-Path $fix $f) -Algorithm SHA256).Hash
    $dest = Join-Path $out "BepInEx\core\$f"
    $have = if (Test-Path $dest) { (Get-FileHash $dest -Algorithm SHA256).Hash } else { "" }
    if ($have -eq $want) {
        Write-Host "   $f = patched ($($want.Substring(0, 12)))"
    } else {
        Write-Warning "$f in game dir is not the patched build ($have) -> replaced with tools\bepinex-fix ($want)"
        Copy-Item (Join-Path $fix $f) $dest -Force
    }
}

# 许可证：游戏目录有 BepInEx 的 LICENSE 就用它，否则用仓库里存的 LGPL-2.1 文本（BepInEx 仓库 LICENSE）
$lic = @("LICENSE", "LICENSE.txt", "BepInEx\LICENSE", "BepInEx\LICENSE.txt") | ForEach-Object { Join-Path $GameDir $_ } | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $lic) { $lic = Join-Path $fix "BepInEx-LICENSE.txt" }
Copy-Into $lic "BepInEx\LICENSE.txt"
Copy-Into (Join-Path $fix "Cpp2IL-LICENSE.txt") "BepInEx\core\Cpp2IL-LICENSE.txt"

Write-Host "== mod + docs"
Copy-Into $dll "BepInEx\plugins\KingdomRogue\KingdomRogue.dll"
Copy-Into (Join-Path $src "Assets\kingdomrogue_font.bundle") "BepInEx\plugins\KingdomRogue\kingdomrogue_font.bundle"
Copy-Into (Join-Path $src "Assets\NotoSansSC-OFL.txt") "BepInEx\plugins\KingdomRogue\NotoSansSC-OFL.txt"

$utf8Bom = New-Object System.Text.UTF8Encoding($true)
function Copy-Doc([string]$from, [string]$baseName) {
    if (-not (Test-Path -LiteralPath $from)) { throw "缺少文档 $from" }
    $content = [IO.File]::ReadAllText($from, [Text.Encoding]::UTF8)
    $content = $content -replace 'KingdomRogue_v<版本>', $name
    [IO.File]::WriteAllText((Join-Path $out "$baseName.md"), $content, $utf8Bom)
    [IO.File]::WriteAllText((Join-Path $out "$baseName.txt"), $content, $utf8Bom)
}
Copy-Doc (Join-Path $docs "发布\使用说明.md") "使用说明"
Copy-Doc (Join-Path $docs "发布\游戏性说明.md") "游戏性说明"
Copy-Doc (Join-Path $docs "当前卡牌清单.md") "当前卡牌清单"

# 不该进包的东西（防御性检查）
foreach ($bad in "BepInEx\interop", "BepInEx\cache", "BepInEx\config", "BepInEx\LogOutput.log", "BepInEx\ErrorLog.log") {
    if (Test-Path (Join-Path $out $bad)) { throw "包里不应有 $bad" }
}
$plugins = @(Get-ChildItem (Join-Path $out "BepInEx\plugins") -Recurse -File)
if ($plugins.Count -ne 3) { throw "plugins 下应只有 KingdomRogue.dll、kingdomrogue_font.bundle、NotoSansSC-OFL.txt：$($plugins.FullName -join ', ')" }

# ---------- 3. zip（条目用 / 分隔，顶层是 KingdomRogue_v<ver>\ 文件夹） ----------
Write-Host "== zip"
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$files = Get-ChildItem $out -Recurse -File -Force
$fs = [IO.File]::Open($zip, [IO.FileMode]::CreateNew)
try {
    $archive = New-Object System.IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($f in $files) {
            $rel = $name + "/" + $f.FullName.Substring($out.Length + 1).Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $rel, [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $archive.Dispose() }
} finally { $fs.Dispose() }

# ---------- 4. 清单 ----------
$manifest = Join-Path $releaseRoot "${name}_files.txt"
$lines = $files | ForEach-Object { "{0,12:N0}  {1}" -f $_.Length, $_.FullName.Substring($out.Length + 1) }
[IO.File]::WriteAllLines($manifest, $lines, $utf8Bom)

$total = ($files | Measure-Object Length -Sum).Sum
$zipSize = (Get-Item $zip).Length
Write-Host ""
Write-Host "== contents ($($files.Count) files, $([math]::Round($total / 1MB, 1)) MB unpacked)"
$groups = $files | Group-Object { $r = $_.FullName.Substring($out.Length + 1); $p = $r.Split('\'); if ($p.Count -ge 3 -and $p[0] -eq "BepInEx") { "$($p[0])\$($p[1])\" } elseif ($p.Count -ge 2) { "$($p[0])\" } else { $r } }
foreach ($g in $groups | Sort-Object Name) {
    $sum = ($g.Group | Measure-Object Length -Sum).Sum
    Write-Host ("  {0,-34} {1,5} files {2,10:N0} KB" -f $g.Name, $g.Count, [math]::Round($sum / 1KB))
}
Write-Host ""
Write-Host "== files outside dotnet\ and BepInEx\unity-libs\ (full list: $manifest)"
$lines | Where-Object { $_ -notmatch '  (dotnet\\|BepInEx\\unity-libs\\)' } | ForEach-Object { Write-Host "  $_" }
Write-Host ""
Write-Host ("== {0}  {1:N1} MB" -f $zip, ($zipSize / 1MB))
