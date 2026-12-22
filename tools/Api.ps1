param([Parameter(Mandatory)][ValidateSet('find','types','members')][string]$Mode, [Parameter(Mandatory)][string]$Arg)
# Usage: Api.ps1 types CurrencyBag,Wharf   /  Api.ps1 find Boat  /  Api.ps1 members maxFarmlands
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "ResolveGameDir.ps1")
$userDotnet = Join-Path $env:USERPROFILE ".dotnet"
if (Test-Path -LiteralPath $userDotnet) {
    $env:PATH = "$userDotnet;$env:PATH"
    if (-not $env:DOTNET_ROOT) { $env:DOTNET_ROOT = $userDotnet }
}
$env:APIDUMP_DLL = Join-Path (Resolve-KingdomGameDir) "BepInEx\interop\Assembly-CSharp.dll"
Push-Location "$here\ApiDump"
try { dotnet run -c Release --no-build -- $Mode $Arg } finally { Pop-Location }
