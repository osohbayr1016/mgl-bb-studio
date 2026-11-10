# Always Load watcher - answers Revit's "Security - Unsigned Add-In" prompt with "Always Load" on EVERY Revit process,
# so development and the engineer's Revit never wait for a click (user decision 2026-11-10: "never stop development").
#
# * Win32 only (EnumWindows + PostMessage): does not block while Revit is busy (UI Automation scans hung for minutes).
# * Touches nothing else: only top-level windows titled "Security - Unsigned Add-In" (or "Security - ...Add-In") owned by Revit.exe.
# * Button: TaskDialog TDM_CLICK_BUTTON (WM_USER+102) with id 1001 = "Always Load" (1002 Load Once, 1003 Do Not Load).
# * One instance per user (named mutex). Log: %APPDATA%\MGL\always-load.log. Stop: create %APPDATA%\MGL\always-load.stop
#
# ASCII-only on purpose (PowerShell 5.1 reads BOM-less files as ANSI).

$ErrorActionPreference = 'SilentlyContinue'
$dir = Join-Path $env:APPDATA 'MGL'
New-Item -ItemType Directory -Force $dir | Out-Null
$log = Join-Path $dir 'always-load.log'
$stop = Join-Path $dir 'always-load.stop'
if (Test-Path $stop) { Remove-Item $stop -Force }

$created = $false
$mutex = New-Object System.Threading.Mutex($true, 'Local\MglAlwaysLoadWatch', [ref]$created)
if (-not $created) { exit 0 }

Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class MglAlwaysLoad {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  public static List<string> Find() {
    var res = new List<string>();
    EnumWindows((h, l) => {
      if (!IsWindowVisible(h)) return true;
      var sb = new StringBuilder(256); GetWindowText(h, sb, 256);
      string t = sb.ToString();
      if (t.StartsWith("Security - ") && t.IndexOf("Add-In", StringComparison.OrdinalIgnoreCase) >= 0) {
        uint pid; GetWindowThreadProcessId(h, out pid);
        res.Add(h.ToInt64() + "|" + pid + "|" + t);
      }
      return true;
    }, IntPtr.Zero);
    return res;
  }
}
"@

function Write-Log($m) { Add-Content -Path $log -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $m) }
Write-Log "watcher started (pid $PID)"
$tries = @{}
while (-not (Test-Path $stop)) {
  foreach ($e in [MglAlwaysLoad]::Find()) {
    $p = $e.Split('|', 3)
    $h = [IntPtr][int64]$p[0]
    $proc = Get-Process -Id ([int]$p[1])
    if (-not $proc -or $proc.ProcessName -ne 'Revit') { continue }
    $n = 0; if ($tries.ContainsKey($p[0])) { $n = $tries[$p[0]] }
    if ($n -ge 5) { continue }
    $tries[$p[0]] = $n + 1
    [void][MglAlwaysLoad]::PostMessage($h, 0x466, [IntPtr]1001, [IntPtr]0)
    Write-Log ("Always Load -> Revit pid " + $p[1] + " '" + $p[2] + "' (try " + ($n + 1) + ")")
  }
  Start-Sleep -Milliseconds 600
}
Write-Log 'watcher stopped'
$mutex.ReleaseMutex()
