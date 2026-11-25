using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Autodesk.Revit.UI;
using MglBb.Core;
using Microsoft.Win32;

namespace MglBb.Infra
{
    /// <summary>
    /// «MGL ББ»-ийн лиценз — компанийн дотоод сүлжээ (хэрэглэгч 2026-11-25: «MGL plug хамааралгүй», 1-р хувилбар).  Үндсэн MGL plugin-оос
    /// хамаарахаа больсон.  Сервер дээрх гарын үсэгтэй жагсаалтыг (BbLicense.SharePaths) уншиж хэрэглэгч + компьютерыг шалгана; амжилттай бол
    /// %APPDATA%\MGL\BbStudio\license.cache-д хуулбар хадгална.  Сервер харагдахгүй үед хуулбараар OfflineDays хоног ажиллана.  Сүлжээ
    /// гацахаас (UNC 20+ сек) ReadTimeoutMs-ээс удвал хуулбар руу шилжинэ.  Нэг сессэд амжилттай онлайн шалгалтын дараа дахин уншихгүй;
    /// офлайн үед 10 минут тутам дахин оролдоно.
    /// </summary>
    internal static class MainPlugin
    {
#if BB_NOLICENSE
        public const bool NoLicense = true;
#else
        public const bool NoLicense = false;
#endif
        private const int ReadTimeoutMs = 4000;
        private static bool _onlineOk;
        private static string _onlineDeny;
        private static DateTime _lastTry = DateTime.MinValue;
        private static readonly object Sync = new object();

        private static string CachePath { get { return Path.Combine(Paths.Root, "license.cache"); } }

        private static string MachineGuid()
        {
            try
            {
                using (RegistryKey k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                    return k?.GetValue("MachineGuid") as string ?? "";
            }
            catch { return ""; }
        }

        /// <summary>Сервер дээрх лицензийн файлын бичвэр; олдоогүй / хугацаа хэтэрсэн бол null.</summary>
        private static string ReadShare()
        {
            Task<string> t = Task.Run(() =>
            {
                foreach (string p in BbLicense.SharePaths)
                {
                    try { if (File.Exists(p)) return File.ReadAllText(p); } catch { }
                }
                return null;
            });
            return t.Wait(ReadTimeoutMs) ? t.Result : null;
        }

        /// <summary>null = зөвшөөрнө; эсвэл хэрэглэгчид хэлэх шалтгаан.  note = анхааруулга (офлайн үлдсэн хоног).</summary>
        private static string Evaluate(out string note)
        {
            note = null;
            string guid = MachineGuid();
            if (BbLicense.OwnerMachines.Contains(BbLicense.MachineHash(guid))) return null;
            string user = Environment.UserName, machine = Environment.MachineName;
            DateTime now = DateTime.UtcNow;
            lock (Sync)
            {
                if (_onlineOk) return null;
                if (_onlineDeny != null && (now - _lastTry).TotalMinutes < 10) return _onlineDeny;   // эрх хассан — хуулбараар тойрохгүй
                string reason = null;
                if ((now - _lastTry).TotalMinutes >= 10 || _lastTry == DateTime.MinValue)
                {
                    _lastTry = now;
                    _onlineDeny = null;
                    string text = ReadShare();
                    if (text != null)
                    {
                        BbLicenseData d = BbLicense.Verify(text, BbLicense.PublicKeyXml, out string err);
                        reason = d == null ? err : BbLicense.Check(d, user, machine, DateTime.Today);
                        if (reason == null)
                        {
                            _onlineOk = true;
                            try { File.WriteAllText(CachePath, BbLicense.CacheWrite(text, now, guid)); } catch { }
                            return null;
                        }
                        _onlineDeny = reason;
                        try { File.Delete(CachePath); } catch { }
                        return reason;   // сервер харагдаж байна, гэхдээ эрхгүй — хуулбар руу ШИЛЖИХГҮЙ (эрх хассан бол шууд хаагдана)
                    }
                }
                // Офлайн: сүүлд амжилттай шалгасан хуулбар.
                string cache = null;
                try { if (File.Exists(CachePath)) cache = File.ReadAllText(CachePath); } catch { }
                if (cache == null || !BbLicense.CacheRead(cache, guid, out string cachedText, out DateTime seen))
                    return "компанийн сервер (" + BbLicense.SharePaths[0] + ") харагдахгүй байна, өмнө нь шалгаж байгаагүй";
                BbLicenseData cd = BbLicense.Verify(cachedText, BbLicense.PublicKeyXml, out string cerr);
                if (cd == null) return cerr;
                reason = BbLicense.Check(cd, user, machine, DateTime.Today) ?? BbLicense.Grace(seen, now, cd.OfflineDays);
                if (reason == null) note = "Компанийн сервер харагдахгүй — офлайн горим, " + BbLicense.DaysLeft(seen, now, cd.OfflineDays) + " хоног үлдсэн.";
                return reason;
            }
        }

        private static bool _noteShown;

        /// <summary>Команд бүрийн эхэнд.  false бол шалтгааныг хэрэглэгчид аль хэдийн хэлсэн (silent бол хэлэхгүй).</summary>
        public static bool EnsureLicensed(bool silent = false)
        {
#if BB_NOLICENSE
            return true;   // лицензгүй туршилтын багц (package.ps1 -NoLicense)
#else
            string reason, note;
            try { reason = Evaluate(out note); }
            catch (Exception ex) { reason = "лицензийн шалгалт унав (" + ex.Message + ")"; note = null; }
            if (reason == null)
            {
                if (note != null && !_noteShown && !silent) { _noteShown = true; TaskDialog.Show("MGL ББ — лиценз", note); }
                return true;
            }
            if (!silent)
                TaskDialog.Show("MGL ББ — лиценз",
                    "«MGL ББ» ажиллах эрхгүй: " + reason + ".\n\n" +
                    "Лиценз компанийн дотоод сүлжээгээр шалгагддаг. Оффисын сүлжээнд холбогдоод дахин оролдоно уу, эсвэл эрх нээлгэхийн тулд доорх " +
                    "мэдээллийг хариуцагчид өгнө үү:\n\n" +
                    "Хэрэглэгч: " + Environment.UserName + "\nКомпьютер: " + Environment.MachineName);
            return false;
#endif
        }
    }
}
