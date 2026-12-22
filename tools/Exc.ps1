param([int]$Since = 0)
# Usage: Exc.ps1 [-Since 行号]  把日志里的异常按「第一条栈帧」分组计数，并输出日志总行数（用来统计新增异常）
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "ResolveGameDir.ps1")
$log = Join-Path (Resolve-KingdomGameDir) "BepInEx\LogOutput.log"
$l = cmd /c "type `"$log`""
"total lines: $($l.Count)"
$res = @{}
for ($i = $Since; $i -lt $l.Count; $i++) {
    if ($l[$i] -match '^Exception: ') {
        $first = ''
        for ($j = $i + 1; $j -lt [Math]::Min($i + 8, $l.Count); $j++) {
            if ($l[$j] -match '^\s*at ') { $first = $l[$j].Trim(); break }
        }
        $k = ($l[$i].Substring(0, [Math]::Min(70, $l[$i].Length))) + ' | ' + $first.Substring(0, [Math]::Min(110, $first.Length))
        if ($res.ContainsKey($k)) { $res[$k]++ } else { $res[$k] = 1 }
    }
}
$res.GetEnumerator() | Sort-Object Value -Descending | ForEach-Object { "$($_.Value)x $($_.Key)" }
