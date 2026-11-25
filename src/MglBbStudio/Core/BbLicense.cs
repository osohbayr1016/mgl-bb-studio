using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MglBb.Core
{
    /// <summary>Лицензийн жагсаалтын нэг мөр: Windows хэрэглэгч + компьютер («*» = аль ч).</summary>
    public sealed class BbLicenseEntry
    {
        public string User = "*";
        public string Machine = "*";
        public string Name = "";
    }

    /// <summary>Гарын үсэгтэй лицензийн агуулга.</summary>
    public sealed class BbLicenseData
    {
        public const string ProductId = "MGL-BB";
        public string Product = ProductId;
        public string Company = "";
        public string Issued = "";          // yyyy-MM-dd
        public string Expires = "";         // yyyy-MM-dd эсвэл хоосон = хугацаагүй
        public int OfflineDays = 7;
        public List<BbLicenseEntry> Entries = new List<BbLicenseEntry>();

        public string ToJson()
        {
            var o = new Dictionary<string, object>
            {
                ["product"] = Product, ["company"] = Company, ["issued"] = Issued, ["expires"] = Expires, ["offlineDays"] = (double)OfflineDays,
                ["entries"] = Entries.Select(e => (object)new Dictionary<string, object> { ["user"] = e.User, ["machine"] = e.Machine, ["name"] = e.Name }).ToList(),
            };
            return BbJson.Write(o, false);
        }

        public static BbLicenseData FromJson(string json)
        {
            object o = BbJson.Parse(json);
            var d = new BbLicenseData
            {
                Product = BbJson.Str(o, "product", ""),
                Company = BbJson.Str(o, "company", ""),
                Issued = BbJson.Str(o, "issued", ""),
                Expires = BbJson.Str(o, "expires", ""),
                OfflineDays = (int)BbJson.Num(o, "offlineDays", 7),
            };
            foreach (object e in BbJson.Arr(o, "entries") ?? new List<object>())
                d.Entries.Add(new BbLicenseEntry { User = BbJson.Str(e, "user", "*"), Machine = BbJson.Str(e, "machine", "*"), Name = BbJson.Str(e, "name", "") });
            return d;
        }
    }

    /// <summary>
    /// «MGL ББ»-ийн дотоод сүлжээний лиценз (хэрэглэгч 2026-11-25: MGL plugin-оос хамааралгүй, 1-р хувилбар).  Компанийн сервер дээр гарын
    /// үсэгтэй жагсаалт (bb.lic) байна; ББ команд бүрийн өмнө уншиж, хэрэглэгч + компьютер жагсаалтад байгааг шалгана.  Сүлжээнд холбогдоогүй үед
    /// сүүлд амжилттай шалгасан хуулбараар OfflineDays хоног ажиллана.  Revit-гүй (тест эмхэтгэнэ); файл, сүлжээ, registry-г Infra/MainPlugin.cs (нэр нь түүхийн; MGL plugin-тэй холбоогүй) хийнэ.
    /// </summary>
    public static class BbLicense
    {
        /// <summary>Олгогчийн нийтийн түлхүүр (нууц түлхүүр зөвхөн BB tootsoo\GalynUs_License\bb\-д).</summary>
        public const string PublicKeyXml = "<RSAKeyValue><Modulus>mvgsVLW8to5H3+juYXnK7UM/CMj2r6aialhV0Pm03ou0/HR7zxY4vvuARaPq45xf2KSnZPZpRiPXzNaJ14WbN5W44pYGDwYfofZB96PIHNU7at6Q/aj+kUe9Dn36cXleWDEOG+eLmQqkBTFCA5R7Cg/XFxKl2HuElUXs2tZ0K885oC1JNLe6TP8Ir7cbybQHP7w9vjxAD+ppJ1vk0JqbJHYqUiRx//xHdQjA5X/z2JVJUVUe0uez2r2hIdk5W/QWP/1as93IgIJgIv4Jc6xTpiV1R/ncp3QrXeTz/x73kDYeU8QH/g7Xji64rkT2bh1YPsm1zbWHjrXsfSWmQQFsWQ==</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

        /// <summary>Хөгжүүлэгчийн компьютер (MachineHash) — лицензгүй ажиллана.</summary>
        public static readonly string[] OwnerMachines = { "ed11178ff88da76a42f82a266310d078779ef94da901820320132c33ca09efa2" };

        /// <summary>Компанийн сервер дээрх лицензийн файл (эхний олдсоныг уншина).</summary>
        public static readonly string[] SharePaths = { @"\\192.168.0.157\02.structure\_MGL_BB_License\bb.lic" };

        // ── Гарын үсэг ────────────────────────────────────────────────────────────────

        /// <summary>Лицензийн файлын бичвэр: {"payload": base64(json), "signature": base64}.</summary>
        public static string Sign(BbLicenseData data, string privateKeyXml)
        {
            byte[] payload = Encoding.UTF8.GetBytes(data.ToJson());
            using (RSA rsa = RSA.Create())
            {
                rsa.FromXmlString(privateKeyXml);
                byte[] sig = rsa.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                return BbJson.Write(new Dictionary<string, object> { ["payload"] = Convert.ToBase64String(payload), ["signature"] = Convert.ToBase64String(sig) });
            }
        }

        /// <summary>Гарын үсгийг шалгаж агуулгыг буцаана; буруу бол null ба шалтгаан.</summary>
        public static BbLicenseData Verify(string fileText, string publicKeyXml, out string error)
        {
            error = null;
            try
            {
                object o = BbJson.Parse(fileText ?? "");
                byte[] payload = Convert.FromBase64String(BbJson.Str(o, "payload", ""));
                byte[] sig = Convert.FromBase64String(BbJson.Str(o, "signature", ""));
                using (RSA rsa = RSA.Create())
                {
                    rsa.FromXmlString(publicKeyXml);
                    if (payload.Length == 0 || !rsa.VerifyData(payload, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                    {
                        error = "лицензийн файлын гарын үсэг буруу (засварласан эсвэл хуурамч)";
                        return null;
                    }
                }
                BbLicenseData d = BbLicenseData.FromJson(Encoding.UTF8.GetString(payload));
                if (d.Product != BbLicenseData.ProductId) { error = "лицензийн файл өөр програмынх"; return null; }
                return d;
            }
            catch (Exception ex)
            {
                error = "лицензийн файл уншигдсангүй (" + ex.Message + ")";
                return null;
            }
        }

        // ── Эрх ────────────────────────────────────────────────────────────────────────

        static bool Eq(string pattern, string value)
        {
            string p = (pattern ?? "").Trim();
            return p.Length == 0 || p == "*" || string.Equals(p, (value ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public static BbLicenseEntry Match(BbLicenseData d, string user, string machine)
        {
            return d?.Entries.FirstOrDefault(e => Eq(e.User, user) && Eq(e.Machine, machine));
        }

        /// <summary>null = зөвшөөрнө; эсвэл хэрэглэгчид хэлэх шалтгаан.</summary>
        public static string Check(BbLicenseData d, string user, string machine, DateTime today)
        {
            if (d == null) return "лиценз алга";
            if (!string.IsNullOrWhiteSpace(d.Expires) &&
                DateTime.TryParseExact(d.Expires.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime exp) && today.Date > exp.Date)
                return "компанийн лицензийн хугацаа " + d.Expires + "-нд дууссан";
            if (Match(d, user, machine) == null) return "энэ хэрэглэгч / компьютер лицензийн жагсаалтад алга";
            return null;
        }

        // ── Офлайн хуулбар ────────────────────────────────────────────────────────────

        /// <summary>Сүүлд амжилттай шалгасан лиценз + цаг; компьютерын түлхүүрээр HMAC (гараар цаг засахаас).</summary>
        public static string CacheWrite(string fileText, DateTime seenUtc, string machineSecret)
        {
            string seen = seenUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
            string body = Convert.ToBase64String(Encoding.UTF8.GetBytes(fileText ?? ""));
            return BbJson.Write(new Dictionary<string, object> { ["seen"] = seen, ["lic"] = body, ["mac"] = Mac(seen + "|" + body, machineSecret) });
        }

        public static bool CacheRead(string cacheText, string machineSecret, out string fileText, out DateTime seenUtc)
        {
            fileText = null; seenUtc = DateTime.MinValue;
            try
            {
                object o = BbJson.Parse(cacheText ?? "");
                string seen = BbJson.Str(o, "seen", ""), body = BbJson.Str(o, "lic", ""), mac = BbJson.Str(o, "mac", "");
                if (seen.Length == 0 || body.Length == 0 || !string.Equals(mac, Mac(seen + "|" + body, machineSecret), StringComparison.Ordinal)) return false;
                seenUtc = DateTime.Parse(seen, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
                fileText = Encoding.UTF8.GetString(Convert.FromBase64String(body));
                return true;
            }
            catch { return false; }
        }

        /// <summary>Офлайн хугацаа: null = зөвшөөрнө; эсвэл шалтгаан.  Цагийг ухрааж тохируулсныг (сүүлд харснаас 1 өдрөөс их өмнө) татгалзана.</summary>
        public static string Grace(DateTime seenUtc, DateTime nowUtc, int offlineDays)
        {
            if (nowUtc < seenUtc.AddDays(-1)) return "компьютерын цаг буруу (сүүлд шалгаснаас өмнөх огноо)";
            if (nowUtc > seenUtc.AddDays(Math.Max(0, offlineDays)))
                return "компанийн сүлжээнд " + Math.Max(0, offlineDays) + " хоногоос удаан холбогдоогүй (сүүлд " + seenUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ")";
            return null;
        }

        public static int DaysLeft(DateTime seenUtc, DateTime nowUtc, int offlineDays)
        {
            return Math.Max(0, (int)Math.Ceiling((seenUtc.AddDays(offlineDays) - nowUtc).TotalDays));
        }

        static string Mac(string text, string secret)
        {
            using (var h = new HMACSHA256(Encoding.UTF8.GetBytes("MGL-BB-cache|" + (secret ?? ""))))
                return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }

        /// <summary>Хөгжүүлэгчийн компьютерыг чөлөөлөх хэш: SHA256(MachineGuid).</summary>
        public static string MachineHash(string machineGuid)
        {
            using (var s = SHA256.Create())
                return BitConverter.ToString(s.ComputeHash(Encoding.UTF8.GetBytes("MGL-BB|" + (machineGuid ?? "").Trim().ToLowerInvariant()))).Replace("-", "").ToLowerInvariant();
        }
    }
}
