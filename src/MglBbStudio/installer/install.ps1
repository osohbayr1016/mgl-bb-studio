# «MGL ББ Студи» — ТУСДАА Revit нэмэлтийн суулгагч / устгагч (хэрэглэгч тутам, admin эрх шаардахгүй).
#
# ⚠️ ҮНДСЭН MGL plugin-ий (RevitMcpAddin) файл, манифест, тохиргоог ХЭЗЭЭ Ч хөндөхгүй:
#   өөрийн манифест  %APPDATA%\Autodesk\Revit\Addins\<он>\MglBbStudio.addin
#   өөрийн DLL       %LOCALAPPDATA%\MGL\BbStudio\<он>\versions\<хувилбар>\
#   өөрийн өгөгдөл   %APPDATA%\MGL\BbStudio\ (сурсан стандарт — устгахад ХАДГАЛАГДАНА)
# ⚠️ Хувилбар бүр өөрийн хавтсанд — Revit нээлттэй байхад DLL түгжигддэг тул шинэ хувилбар хажууд нь суугаад манифест л солигдоно.
# ⚠️ UTF-8 BOM-той (Windows PowerShell 5.1 кирилл уншихад).

[CmdletBinding()]
param(
  [switch]$Uninstall,
  [switch]$Quiet,
  # Багцтай ирсэн компанийн тохиргоог (settings\ — сурсан стандарт, алтан дүрэм, зургийн загвар, батлагдсан family, түүврийн сан) суулгахгүй.
  [switch]$KeepSettings
)

$ErrorActionPreference = 'Stop'
$AddInId  = 'b6d2f1a4-3c8e-4e7b-9a51-0f2c7d8e9a13'
$Here     = Split-Path -Parent $MyInvocation.MyCommand.Path
# Тестийн гарц (ажилтан ХЭЗЭЭ Ч тавихгүй): тусгаарласан хавтсанд суулгаж шалгах.
$AppData  = if ($env:MGL_BBS_TEST_APPDATA) { $env:MGL_BBS_TEST_APPDATA } else { [Environment]::GetFolderPath('ApplicationData') }
$Local    = if ($env:MGL_BBS_TEST_LOCALAPPDATA) { $env:MGL_BBS_TEST_LOCALAPPDATA } else { [Environment]::GetFolderPath('LocalApplicationData') }
$AnyYear  = $env:MGL_BBS_TEST_ANYYEAR -eq '1'
$Version  = (Get-Content (Join-Path $Here 'version.txt') -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -First 1)
if (-not $Version) { $Version = '0.0.0' }

# Суулгалтын тэмдэглэл (2026-12-01: өөр компьютерт «Revit дээр гарч ирэхгүй» гэхэд шалтгааныг олохын тулд) — багцын хавтсанд ба %TEMP%-д.
$LogLines = New-Object System.Collections.Generic.List[string]
function Say([string]$m) { $LogLines.Add($m); if (-not $Quiet) { Write-Host $m } }
function Note([string]$m) { $LogLines.Add($m) }
function Save-Log {
  foreach ($p in @((Join-Path $Here 'install-log.txt'), (Join-Path $env:TEMP 'MGL-BB-install-log.txt'))) {
    try { [IO.File]::WriteAllLines($p, $LogLines, (New-Object Text.UTF8Encoding($true))) } catch { }
  }
}
try {
  $os = (Get-CimInstance Win32_OperatingSystem -ErrorAction Stop)
  Note ("== MGL BB Studio $Version  " + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
  Note ("user $env:USERDOMAIN\$env:USERNAME  computer $env:COMPUTERNAME  OS $($os.Caption) $($os.Version)  PowerShell $($PSVersionTable.PSVersion)")
} catch { Note ("user $env:USERNAME  PowerShell $($PSVersionTable.PSVersion)") }
Note ("package $Here")
Note ("AppData $AppData")
Note ("LocalAppData $Local")
# Zip-ийг өөр компьютероос / интернэтээс авахад Windows файл бүрийг «блоклогдсон» гэж тэмдэглэдэг (Zone.Identifier) — Revit 2024 (.NET Framework)
# блоклогдсон DLL-ийг ачаалдаггүй тул таб гарч ирдэггүй.  Багцын бүх файлын тэмдгийг эхлээд арилгана.
try { Get-ChildItem -LiteralPath $Here -Recurse -File -ErrorAction SilentlyContinue | Unblock-File -ErrorAction SilentlyContinue } catch { }
# Админ эрхээр (өөр хэрэглэгчийн нэрээр) ажиллуулбал нэмэлт ТЭР хэрэглэгчид сууж, Revit ажиллуулдаг хүнд харагдахгүй.
try {
  $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
  if ($admin) { Say "АНХААР: админ эрхээр ажиллаж байна.  Нэмэлт «$env:USERNAME» хэрэглэгчид сууна — Revit-ийг өөр хэрэглэгчээр ажиллуулдаг бол тэр хэрэглэгчээр (админ эрхгүй) Install.bat-ыг давхар товшиж суулгана уу." }
} catch { }

$years = Get-ChildItem -Path $Here -Directory | Where-Object { $_.Name -match '^20\d\d$' } | Select-Object -ExpandProperty Name
if (-not $years) { Say 'Багцад Revit оны хавтас (2024…2027) алга.'; exit 1 }

$done = @()
foreach ($y in $years) {
  $addinDir = Join-Path $AppData "Autodesk\Revit\Addins\$y"
  $manifest = Join-Path $addinDir 'MglBbStudio.addin'
  $root     = Join-Path $Local "MGL\BbStudio\$y"
  if ($Uninstall) {
    if (Test-Path $manifest) { Remove-Item $manifest -Force }
    if (Test-Path $root) { try { Remove-Item $root -Recurse -Force } catch { Say "  ${y}: зарим DLL түгжигдсэн (Revit нээлттэй) — дараа нь устгана уу: $root" } }
    $done += "$y устгагдлаа"
    continue
  }
  # Revit тэр он суусан эсэх: Addins хавтас (Revit анх нээгдэхэд үүсдэг) эсвэл Program Files.
  $installed = $AnyYear -or (Test-Path $addinDir) -or (Test-Path "C:\Program Files\Autodesk\Revit $y\Revit.exe")
  Note ("Revit ${y}: installed=$installed  addins=" + (Test-Path $addinDir) + "  exe=" + (Test-Path "C:\Program Files\Autodesk\Revit $y\Revit.exe"))
  if (-not $installed) { continue }
  $dst = Join-Path $root "versions\$Version"
  New-Item -ItemType Directory -Force -Path $dst | Out-Null
  Copy-Item -Path (Join-Path $Here "$y\*") -Destination $dst -Recurse -Force
  $dll = Join-Path $dst 'MglBbStudio.dll'
  if (-not (Test-Path $dll)) { Say "  ${y}: MglBbStudio.dll олдсонгүй — алгасав."; continue }
  New-Item -ItemType Directory -Force -Path $addinDir | Out-Null
  $xml = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>MGL ББ Студи</Name>
    <Assembly>$([Security.SecurityElement]::Escape($dll))</Assembly>
    <AddInId>$AddInId</AddInId>
    <FullClassName>MglBb.App</FullClassName>
    <VendorId>MGL</VendorId>
    <VendorDescription>MGL E&amp;C — бүтээцийн ажлын зураг (тусдаа нэмэлт)</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
  [IO.File]::WriteAllText($manifest, $xml, (New-Object Text.UTF8Encoding($true)))
  # Суусан файлууд блоклогдсон хэвээр үлдэхгүй (Revit ачаалахгүй болдог) — шалгаад тэмдэглэлд бичнэ.
  try { Get-ChildItem -LiteralPath $dst -Recurse -File | Unblock-File -ErrorAction SilentlyContinue } catch { }
  $blocked = $false
  try { $blocked = [bool](Get-Item -LiteralPath $dll -Stream Zone.Identifier -ErrorAction SilentlyContinue) } catch { }
  Note ("  ${y}: dll $dll  (" + (Get-Item -LiteralPath $dll).Length + " bytes, blocked=$blocked)")
  Note ("  ${y}: manifest $manifest  exists=" + (Test-Path -LiteralPath $manifest))
  if ($blocked) { Say "  ${y}: АНХААР — DLL «блоклогдсон» хэвээр байна.  Файл дээр баруун товч → Properties → Unblock: $dll" }
  # Хуучин хувилбарын хавтсыг цэвэрлэнэ (түгжигдсэн бол үлдээнэ — дараагийн суулгалтаар).
  Get-ChildItem (Join-Path $root 'versions') -Directory | Where-Object { $_.Name -ne $Version } | ForEach-Object { try { Remove-Item $_.FullName -Recurse -Force } catch { } }
  $done += "Revit $y"
}

if ($Uninstall) { Say ('MGL ББ Студи: ' + ($done -join ', ')); Save-Log; exit 0 }
if (-not $done) {
  # Энэ нэмэлт Revit 2024–2027-д л ажиллана — өөр хувилбар суусан бол аль нь болохыг хэлнэ.
  $others = @(Get-ChildItem 'C:\Program Files\Autodesk' -Directory -Filter 'Revit 20*' -ErrorAction SilentlyContinue | ForEach-Object Name)
  Say ('Суусан Revit 2024–2027 олдсонгүй тул суулгасангүй.' + $(if ($others.Count -gt 0) { '  Энэ компьютерт байгаа нь: ' + ($others -join ', ') + ' — MGL ББ Студи эдгээрийг дэмжихгүй.' } else { '  Revit суугаагүй, эсвэл нэг ч удаа нээгээгүй байна.' }))
  Save-Log
  exit 1
}

# Компанийн тохиргоо (хэрэглэгч 2026-11-27: өөр компьютерт ижил үр дүн гарах ёстой): багцын settings\ доторхийг %APPDATA%\MGL\BbStudio-д хуулна.
# Тэнд байсан ижил нэртэй файл / хавтсыг эхлээд settings-backup\before-install-<огноо>\-д НӨӨЦӨЛНӨ (устгахгүй).
$setSrc = Join-Path $Here 'settings'
if ((Test-Path $setSrc) -and -not $KeepSettings) {
  $data = Join-Path $AppData 'MGL\BbStudio'
  New-Item -ItemType Directory -Force -Path $data | Out-Null
  $items = @(Get-ChildItem -LiteralPath $setSrc -Force)
  $old = @($items | Where-Object { Test-Path -LiteralPath (Join-Path $data $_.Name) })
  $bak = ''
  if ($old.Count -gt 0) {
    $bak = Join-Path $data ('settings-backup\before-install-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
    New-Item -ItemType Directory -Force -Path $bak | Out-Null
    foreach ($o in $old) { Copy-Item -LiteralPath (Join-Path $data $o.Name) -Destination $bak -Recurse -Force }
  }
  foreach ($i in $items) {
    # Стандарт, алтан дүрэм, загварын хавтсыг бүхлээр нь солино (хуучин, багцад байхгүй загвар / дүрэм холилдож үлдэхгүй) — хуучин нь нөөцөд бий.
    # Бусад хавтас (төсөл тус бүрийн сурсан арматур, family, загвар …) нэмэгдэж нийлнэ: тэр хүний өөрийн төслийн файл устахгүй.
    $target = Join-Path $data $i.Name
    if ($i.PSIsContainer -and (@('standard', 'golden', 'golden-rules', 'styles') -contains $i.Name) -and (Test-Path -LiteralPath $target)) { Remove-Item -LiteralPath $target -Recurse -Force }
    Copy-Item -LiteralPath $i.FullName -Destination $data -Recurse -Force
  }
  Say ("Компанийн тохиргоо суулаа (" + $items.Count + " зүйл): сурсан стандарт, алтан дүрэм, зургийн загвар, батлагдсан family, түүврийн сан." + $(if ($bak) { "  Өмнөх тохиргооны нөөц: $bak" } else { '' }))
}
Say ("MGL ББ Студи $Version суулаа: " + ($done -join ', ') + ".  Revit-ийг ХААЖ дахин нээхэд «MGL ББ» таб гарна.")
Say "Анх нээхэд Revit «гарын үсэггүй нэмэлт» гэж асуувал «Always Load» дарна («Do Not Load» дарсан бол таб гарахгүй — дахин суулгаад Revit-ээ нээнэ)."
Say ("Таб гарахгүй бол энэ хоёр файлыг хөгжүүлэгчид илгээнэ үү: " + (Join-Path $Here 'install-log.txt') + "  ба  " + (Join-Path $AppData 'MGL\BbStudio\startup-error.txt'))
Save-Log
exit 0
