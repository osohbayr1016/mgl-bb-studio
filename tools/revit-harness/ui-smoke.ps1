# Pre-install UI smoke test (user 2026-12-01: "improve, but the plug must not break").
# Opens every main MGL BB window in the private harness Revit, takes a picture of it, closes it with its cancel button,
# and reports one line per tool: window appeared / no window / gate error.  Changes nothing in the model (every window is cancelled).
#
#   start.ps1 -Year 2027 -Run <run> -Beside ;  gate.ps1 -Run <run> -GateArgs "opendetach:<copy.rvt>" -Dll <dll>
#   ui-smoke.ps1 -Run <run> -Dll <dll> [-BeamMark <mark>] [-ColumnMark <mark>] [-Sheets "4-1|4-2"] [-Only qa,beamrebar]
#
# Exit code 0 = every tool that should show a window showed one and no gate call reported an exception.
# ASCII only on purpose (Windows PowerShell 5.1 reads it without a BOM); Mongolian button names are built from code points.
param(
  [Parameter(Mandatory = $true)][string]$Run,
  [Parameter(Mandatory = $true)][string]$Dll,
  [string]$BeamMark = '',
  [string]$ColumnMark = '',
  [string]$Sheets = '',
  [string[]]$Only = @(),
  [int]$WindowTimeoutSec = 90
)
$ErrorActionPreference = 'Continue'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Only = @($Only | ForEach-Object { $_ -split '[,; ]' } | Where-Object { $_ })
$rp = [int]((Get-Content (Join-Path $Run 'pids.txt')) -split '\s+' | Where-Object { $_ } | Select-Object -First 1)
$out = Join-Path $Run ('smoke-' + (Get-Date -Format 'HHmmss'))
New-Item -ItemType Directory -Force -Path $out | Out-Null
# "??????????" (cancel) and "????????" (close)
$Cancel = -join ([char[]](0x0411, 0x043E, 0x043B, 0x0438, 0x0445))
$Close = -join ([char[]](0x0425, 0x0430, 0x0430, 0x0445))

Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text; using System.Collections.Generic;
public static class SmokeWin {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  public static List<IntPtr> Mgl(uint pid) {
    var res = new List<IntPtr>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) { var t = new StringBuilder(400); GetWindowText(h, t, 400); if (t.ToString().StartsWith("MGL")) res.Add(h); } return true; }, IntPtr.Zero);
    return res;
  }
}
"@
function Close-Leftovers { foreach ($h in [SmokeWin]::Mgl([uint32]$rp)) { [void][SmokeWin]::PostMessage($h, 0x0010, [IntPtr]0, [IntPtr]0) } }

# name, gate op, needs (beam / column / sheets / none), window (must / may: 'may' tools answer with a plain Revit message when the model has no data for them)
$tools = @(
  @('generate',    'ui:cmd=generate',      'beam'),
  @('annotate',    'ui:cmd=annotate',      'none', 'may'),
  @('issues',      'ui:cmd=issues',        'none', 'may'),
  @('settings',    'ui:cmd=settings',      'none'),
  @('beamrebar',   'ui:cmd=beamrebar',     'beam'),
  @('colrebar',    'ui:cmd=colrebar',      'column'),
  @('qa',          'checkui:cmd=qa',       'sheets'),
  @('quantity',    'checkui:cmd=quantity', 'none'),
  @('clash',       'checkui:cmd=clash',    'none'),
  @('stale',       'checkui:cmd=stale',    'none', 'may')
)
$rows = @()
$fail = 0
foreach ($t in $tools) {
  $name = $t[0]; $op = $t[1]; $need = $t[2]; $may = ($t.Count -gt 3 -and $t[3] -eq 'may')
  if ($Only.Count -gt 0 -and $Only -notcontains $name) { continue }
  if ($need -eq 'beam') { if (-not $BeamMark) { $rows += "$name`tSKIP (no -BeamMark)"; continue }; $op += ";marks=$BeamMark" }
  if ($need -eq 'column') { if (-not $ColumnMark) { $rows += "$name`tSKIP (no -ColumnMark)"; continue }; $op += ";marks=$ColumnMark" }
  if ($need -eq 'sheets' -and $Sheets) { $op += ";sheets=$Sheets" }
  Close-Leftovers
  $dir = Join-Path $out $name
  $gout = Join-Path $out "$name-gate.txt"
  $g = Start-Process powershell -PassThru -WindowStyle Hidden -RedirectStandardOutput $gout -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $Here 'gate.ps1'), '-Run', ('"' + $Run + '"'), '-Id', "smoke-$name", '-GateArgs', ('"' + $op + '"'), '-Dll', ('"' + $Dll + '"'), '-TimeoutSec', '600')
  $log = & (Join-Path $Here 'ui-drive.ps1') -RevitPid $rp -OutDir $dir -Steps $Cancel -TimeoutSec $(if ($may) { [Math]::Min(25, $WindowTimeoutSec) } else { $WindowTimeoutSec }) 6>&1 | Out-String
  $shown = $log -match "step 1 window '([^']*)'"
  $title = if ($shown) { $Matches[1] } else { '' }
  $pressed = $log -match 'pressed'
  if ($shown -and -not $pressed) {
    # no cancel button under that name: try "close", then WM_CLOSE
    Close-Leftovers
  }
  if (-not $g.WaitForExit(120000)) { Close-Leftovers; [void]$g.WaitForExit(30000) }
  if (-not $g.HasExited) { try { $g.Kill() } catch { } }
  $gtxt = if (Test-Path $gout) { Get-Content $gout -Raw -Encoding UTF8 } else { '' }
  $err = $gtxt -match 'Exception|EXCEPTION|gate error|TIMEOUT'
  $state = if ($err) { 'GATE ERROR' } elseif ($shown) { 'OK' } elseif ($may) { 'OK (no window: nothing to show in this model)' } else { 'NO WINDOW' }
  if ($state -notlike 'OK*') { $fail++ }
  $rows += ("{0}`t{1}`t{2}`t{3}" -f $name, $state, $title, $(if ($pressed) { 'cancelled' } elseif ($shown) { 'closed' } else { '' }))
}
Close-Leftovers
$rows | Set-Content (Join-Path $out 'smoke.txt') -Encoding UTF8
$rows
"smoke: $($rows.Count) tools, $fail not OK  ->  $out"
exit $(if ($fail -gt 0) { 1 } else { 0 })
