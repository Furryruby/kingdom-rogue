param([Parameter(Mandatory)][ValidateSet('find','types','members')][string]$Mode, [Parameter(Mandatory)][string]$Arg)
# Usage: Api.ps1 types CurrencyBag,Wharf   /  Api.ps1 find Boat  /  Api.ps1 members maxFarmlands
$env:PATH = "C:\Users\yrli2\.dotnet;$env:PATH"
$env:DOTNET_ROOT = "C:\Users\yrli2\.dotnet"
$env:APIDUMP_DLL = "D:\SteamLibrary\steamapps\common\Kingdom Two Crowns\BepInEx\interop\Assembly-CSharp.dll"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location "$here\ApiDump"
try { dotnet run -c Release --no-build -- $Mode $Arg } finally { Pop-Location }
