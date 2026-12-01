# «MGL ББ Студи» багц: Revit 2024–2027-д бүтээж, тусдаа zip (суулгагчтай) үүсгэнэ.
#   powershell -ExecutionPolicy Bypass -File package.ps1 [-Version 0.1.0] [-Years 2024,2027]
# Гаралт: <репо>\dist\<хувилбар>\MGL-BB-Studio-<хувилбар>.zip
# ⚠️ Үндсэн MGL plugin-ий багцтай ХОЛБООГҮЙ — энэ бол тусдаа нэмэлт.

[CmdletBinding()]
param(
  [string]$Version = '',
  [string[]]$Years = @('2024', '2025', '2026', '2027'),
  # Лицензийн шалгалтгүй туршилтын багц (үндсэн MGL plugin шаардахгүй) — zip нэрэнд «-nolicense».
  [switch]$NoLicense,
  # «MGL Арматурын шошго» (Tag align, Давхар шошго) нэмэлтийг мөн багцад: RebarTag\ дэд хавтас, Install.bat хоёуланг суулгана (хэрэглэгч 2026-11-27).
  [switch]$WithRebarTag,
  # Энэ компьютерийн компанийн тохиргоог (%APPDATA%\MGL\BbStudio: сурсан стандарт, алтан дүрэм, зургийн загвар, батлагдсан family, түүврийн сан —
  # installer\settings-items.txt-ийн жагсаалт) багцад settings\ болгож оруулна; суулгагч тэр компьютерт суулгана (хэрэглэгч 2026-11-27).
  [switch]$WithSettings
)

$ErrorActionPreference = 'Stop'
# `powershell -File … -Years 2024,2027` нь «2024,2027»-ыг НЭГ мөр болгож дамжуулдаг — өөрсдөө хуваана.
$Years = @($Years | ForEach-Object { $_ -split '[,; ]' } | Where-Object { $_ } | ForEach-Object { [int]$_ })
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Proj = Join-Path $Here 'MglBbStudio.csproj'
if (-not $Version) {
  $m = Select-String -Path $Proj -Pattern '<Version>([^<]+)</Version>' | Select-Object -First 1
  $Version = $m.Matches[0].Groups[1].Value
}
$Dist  = Join-Path $Here "..\..\dist\$Version"
$Stage = Join-Path $Dist 'stage'
if (Test-Path $Stage) { Remove-Item $Stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $Stage | Out-Null

foreach ($y in $Years) {
  $cfg = "Release R$($y - 2000)"
  Write-Host "== $cfg"
  & dotnet build $Proj -c $cfg -p:Platform=x64 -p:Version=$Version "-p:NoLicense=$(if ($NoLicense) { 'true' } else { 'false' })" -v q -nologo
  if ($LASTEXITCODE -ne 0) { throw "Бүтээлт унав: $cfg" }
  $out = Join-Path $Here "bin\x64\$cfg"
  $dst = Join-Path $Stage "$y"
  New-Item -ItemType Directory -Force -Path $dst | Out-Null
  # Зөвхөн өөрийн DLL (Revit API, .NET сангууд Revit-тэй хамт ирдэг).
  Copy-Item (Join-Path $out 'MglBbStudio.dll') $dst
  if (Test-Path (Join-Path $out 'MglBbStudio.pdb')) { Copy-Item (Join-Path $out 'MglBbStudio.pdb') $dst }
}

# «Өнгөөр ялгах»-ын LIRA уншигч (net48, тусдаа процесс) — он бүрийн хавтсанд DLL-ийн хажууд (ColorFlow нь App.AssemblyPath-ын хавтаснаас хайна).
$Lira = Join-Path $Here '..\MglLiraSections\MglLiraSections.csproj'
& dotnet build $Lira -c Release -v q -nologo
if ($LASTEXITCODE -ne 0) { throw 'Бүтээлт унав: MglLiraSections' }
foreach ($y in $Years) {
  Copy-Item (Join-Path $Here '..\MglLiraSections\bin\Release\MglLiraSections.exe') (Join-Path $Stage "$y")
  $cfgFile = Join-Path $Here '..\MglLiraSections\bin\Release\MglLiraSections.exe.config'
  if (Test-Path $cfgFile) { Copy-Item $cfgFile (Join-Path $Stage "$y") }
}

Copy-Item (Join-Path $Here 'installer\install.ps1') $Stage
Set-Content -Path (Join-Path $Stage 'version.txt') -Value $Version -Encoding UTF8
if ($WithSettings) {
  $SetSrc = Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'MGL\BbStudio'
  $SetDst = Join-Path $Stage 'settings'
  New-Item -ItemType Directory -Force -Path $SetDst | Out-Null
  $n = 0
  foreach ($name in (Get-Content (Join-Path $Here 'installer\settings-items.txt') -Encoding UTF8 | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
    $p = Join-Path $SetSrc $name
    if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination $SetDst -Recurse -Force; $n++ }
  }
  if (-not (Test-Path (Join-Path $SetDst 'standard.json'))) { throw 'settings: standard.json not found on this PC' }
  Write-Host "settings: $n items from $SetSrc"
}
$tagInstall = ''
$tagUninstall = ''
if ($WithRebarTag) {
  $TagHere = Join-Path $Here '..\MglRebarTag'
  $tm = Select-String -Path (Join-Path $TagHere 'MglRebarTag.csproj') -Pattern '<Version>([^<]+)</Version>' | Select-Object -First 1
  $TagVersion = $tm.Matches[0].Groups[1].Value
  & (Join-Path $TagHere 'package.ps1') -Years ($Years -join ',')
  $TagStage = Join-Path $Here "..\..\dist\RebarTag\$TagVersion\stage"
  if (-not (Test-Path (Join-Path $TagStage 'install.ps1'))) { throw 'RebarTag stage not found' }
  Copy-Item $TagStage (Join-Path $Stage 'RebarTag') -Recurse
  $tagInstall = "powershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0RebarTag\install.ps1`"`r`n"
  $tagUninstall = "powershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0RebarTag\install.ps1`" -Uninstall`r`n"
}
# Zip-ийг задлалгүй, Windows-ийн zip цонхон дотроос Install.bat-ыг ажиллуулбал зөвхөн .bat нь түр хавтсанд задардаг тул юу ч суудаггүй
# (2026-12-01: өөр компьютерт «Revit дээр гарч ирэхгүй») — эхлээд шалгаж ойлгомжтой хэлнэ.  .bat нь ASCII тул латин үсгээр.
$guard = "if not exist `"%~dp0install.ps1`" (`r`n  echo.`r`n  echo  ZIP file-iig ehleed BUHLEER NI zadlana uu:`r`n  echo  zip deer baruun tovch -^> `"Extract All...`" -^> zadalsan havtsaas Install.bat-iig ajilluulna.`r`n  echo  ^(The zip must be extracted first: right-click the zip, Extract All, then run Install.bat from the extracted folder.^)`r`n  echo.`r`n  pause`r`n  exit /b 1`r`n)`r`n"
$bat = "@echo off`r`n${guard}powershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0install.ps1`"`r`n${tagInstall}pause`r`n"
[IO.File]::WriteAllText((Join-Path $Stage 'Install.bat'), $bat, (New-Object Text.ASCIIEncoding))
$ubat = "@echo off`r`npowershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0install.ps1`" -Uninstall`r`n${tagUninstall}pause`r`n"
[IO.File]::WriteAllText((Join-Path $Stage 'Uninstall.bat'), $ubat, (New-Object Text.ASCIIEncoding))
Copy-Item (Join-Path $Here 'installer\README.txt') $Stage

$zip = Join-Path $Dist "MGL-BB-Studio-$Version$(if ($NoLicense) { '-nolicense' }).zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $Stage '*') -DestinationPath $zip
$h = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
Write-Host "OK $zip"
Write-Host "sha256 $h"
