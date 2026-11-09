using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MglLiraSections
{
    /// <summary>
    /// LIRA-гийн сан цонхгүй процесст ч асуулт гаргаж ХҮЛЭЭДЭГ (хэмжсэн: 10.12-ийн файлыг 10.8 «Attempt to open the file by an earlier version … Continue anyway?»).
    /// ЗӨВХӨН өөрийн процессын цонхыг харна: хуучин хувилбарын асуултад «No» (өгөгдөл эвдэхгүй; дараагийн хувилбараар оролдоно), бусад мэдээллийн цонхонд OK / Yes
    /// (бид зөвхөн хуулбарыг уншдаг, хадгалдаггүй).  Цонхны бичвэрийг stderr-д бичнэ.
    /// </summary>
    internal static class DialogWatch
    {
        public static volatile bool RefusedOlder;

        public static void Start()
        {
            var t = new Thread(Loop) { IsBackground = true, Name = "dialog-watch" };
            t.Start();
        }

        private static void Loop()
        {
            uint me = (uint)Process.GetCurrentProcess().Id;
            var seen = new HashSet<IntPtr>();
            while (true)
            {
                try
                {
                    EnumWindows((h, l) =>
                    {
                        GetWindowThreadProcessId(h, out uint pid);
                        if (pid != me || !IsWindowVisible(h) || Class(h) != "#32770") return true;
                        var buttons = new List<KeyValuePair<string, IntPtr>>();
                        var text = new StringBuilder();
                        EnumChildWindows(h, (c, l2) =>
                        {
                            string cls = Class(c), s = Text(c);
                            if (cls == "Button") buttons.Add(new KeyValuePair<string, IntPtr>(s.Replace("&", ""), c));
                            else if (s.Length > 0) text.Append(s).Append(' ');
                            return true;
                        }, IntPtr.Zero);
                        string msg = text.ToString().Trim();
                        bool older = msg.IndexOf("earlier version", StringComparison.OrdinalIgnoreCase) >= 0 || msg.IndexOf("более ранней верси", StringComparison.OrdinalIgnoreCase) >= 0;
                        string[] prefer = older ? new[] { "No", "Нет" } : new[] { "OK", "Yes", "Да", "Ок" };
                        foreach (string want in prefer)
                            foreach (var b in buttons)
                                if (string.Equals(b.Key.Trim(), want, StringComparison.OrdinalIgnoreCase))
                                {
                                    if (seen.Add(h)) Console.Error.WriteLine("LIRA цонх: «" + msg + "» → " + want);
                                    if (older) RefusedOlder = true;
                                    PostMessage(b.Value, 0x00F5, IntPtr.Zero, IntPtr.Zero);   // BM_CLICK
                                    return true;
                                }
                        return true;
                    }, IntPtr.Zero);
                }
                catch { }
                if (RefusedOlder)
                {
                    // Хуучин хувилбар нээхээс татгалзсан ч LIRA гацаж болно — дуудагч дараагийн хувилбараар оролдоно.
                    Thread.Sleep(3000);
                    Environment.Exit(4);
                }
                Thread.Sleep(300);
            }
        }

        private static string Class(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, sb.Capacity); return sb.ToString(); }
        private static string Text(IntPtr h) { var sb = new StringBuilder(1024); GetWindowText(h, sb, sb.Capacity); return sb.ToString(); }

        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr p, EnumProc f, IntPtr l);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    }
}
