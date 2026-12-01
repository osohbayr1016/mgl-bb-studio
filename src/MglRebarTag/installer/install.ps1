# «MGL Арматурын шошго» (Tag align) — ТУСДАА Revit нэмэлтийн суулгагч / устгагч (хэрэглэгч тутам, admin эрх шаардахгүй).
#
# ⚠️ ББ Студи болон үндсэн MGL plugin-ий файл, манифестийг ХӨНДӨХГҮЙ:
#   өөрийн манифест  %APPDATA%\Autodesk\Revit\Addins\<он>\MglRebarTag.addin
#   өөрийн DLL       %LOCALAPPDATA%\MGL\RebarTag\<он>\versions\<хувилбар>\
# ⚠️ Хувилбар бүр өөрийн хавтсанд — Revit нээлттэй байхад DLL түгжигддэг тул шинэ хувилбар хажууд нь суугаад манифест л солигдоно.
# ⚠️ UTF-8 BOM-той (Windows PowerShell 5.1 кирилл уншихад).

[CmdletBinding()]
param(
  [switch]$Uninstall,
  [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$AddInId  = '9672f6c8-e36a-44dc-baf6-3073eeed774a'
$Here     = Split-Path -Parent $MyInvocation.MyCommand.Path
$AppData  = [Environment]::GetFolderPath('ApplicationData')
$Local    = [Environment]::GetFolderPath('LocalApplicationData')
$Version  = (Get-Content (Join-Path $Here 'version.txt') -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -First 1)
if (-not $Version) { $Version = '0.0.0' }

function Say([string]$m) { if (-not $Quiet) { Write-Host $m } }

$years = Get-ChildItem -Path $Here -Directory | Where-Object { $_.Name -match '^20\d\d$' } | Select-Object -ExpandProperty Name
if (-not $years) { Say 'Багцад Revit оны хавтас (2024…2027) алга.'; exit 1 }

$done = @()
foreach ($y in $years) {
  $addinDir = Join-Path $AppData "Autodesk\Revit\Addins\$y"
  $manifest = Join-Path $addinDir 'MglRebarTag.addin'
  $root     = Join-Path $Local "MGL\RebarTag\$y"
  if ($Uninstall) {
    if (Test-Path $manifest) { Remove-Item $manifest -Force }
    if (Test-Path $root) { try { Remove-Item $root -Recurse -Force } catch { Say "  ${y}: DLL түгжигдсэн (Revit нээлттэй) — дараа нь устгана уу: $root" } }
    $done += "$y устгагдлаа"
    continue
  }
  # Revit тэр он суусан эсэх: Addins хавтас (Revit анх нээгдэхэд үүсдэг) эсвэл Program Files.
  $installed = (Test-Path $addinDir) -or (Test-Path "C:\Program Files\Autodesk\Revit $y\Revit.exe")
  if (-not $installed) { continue }
  $dst = Join-Path $root "versions\$Version"
  New-Item -ItemType Directory -Force -Path $dst | Out-Null
  Copy-Item -Path (Join-Path $Here "$y\*") -Destination $dst -Recurse -Force
  $dll = Join-Path $dst 'MglRebarTag.dll'
  # Өөр компьютероос авсан zip-ийн файл «блоклогдсон» байдаг — Revit 2024 тийм DLL-ийг ачаалдаггүй.
  try { Get-ChildItem -LiteralPath $dst -Recurse -File | Unblock-File -ErrorAction SilentlyContinue } catch { }
  if (-not (Test-Path $dll)) { Say "  ${y}: MglRebarTag.dll олдсонгүй — алгасав."; continue }
  New-Item -ItemType Directory -Force -Path $addinDir | Out-Null
  $xml = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>MGL Арматурын шошго</Name>
    <Assembly>$([Security.SecurityElement]::Escape($dll))</Assembly>
    <AddInId>$AddInId</AddInId>
    <FullClassName>MglRebarTag.App</FullClassName>
    <VendorId>MGL</VendorId>
    <VendorDescription>MGL E&amp;C — Tag align (тусдаа нэмэлт)</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
  [IO.File]::WriteAllText($manifest, $xml, (New-Object Text.UTF8Encoding($true)))
  # Хуучин хувилбарын хавтсыг цэвэрлэнэ (түгжигдсэн бол үлдээнэ — дараагийн суулгалтаар).
  Get-ChildItem (Join-Path $root 'versions') -Directory | Where-Object { $_.Name -ne $Version } | ForEach-Object { try { Remove-Item $_.FullName -Recurse -Force } catch { } }
  $done += "Revit $y"
}

if ($Uninstall) { Say ('MGL Арматурын шошго: ' + ($done -join ', ')); exit 0 }
if (-not $done) { Say 'Суусан Revit (2024–2027) олдсонгүй.'; exit 1 }
Say ("MGL Арматурын шошго $Version суулаа: " + ($done -join ', ') + ".  Revit-ийг дахин нээхэд «MGL ББ» табд «Tag align» товч гарна.")
exit 0
