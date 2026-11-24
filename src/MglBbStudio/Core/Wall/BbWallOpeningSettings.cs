using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>
    /// Нээлхийн (хаалга, цонх, нүх) арматурын тохиргоо — хэрэглэгч 2026-11-24: Naviate «Opening Reinforcement» шиг арматурчлах функц.
    /// Тал: 1 = дээд, 2 = баруун (ханын тэнхлэгийн төгсгөлийн тал), 3 = доод, 4 = зүүн (эхлэлийн тал).
    /// <list type="bullet">
    /// <item>Хийцийн (П) саваа — нээлхийн ирмэгийг битүүлнэ: хөлийн урт L (0 = зоолтын урт), Ø, хэлбэр («U» = П, «C» = дэгээтэй П), дэгээ, алхам;</item>
    /// <item>Үндсэн саваа — ирмэг бүрийн дагуу, булангаас L1 / L2 (×Φ) сунгана, тоо ба алхам;</item>
    /// <item>Диагональ саваа — булан бүрд 45°, L1 / L2 (×Φ), тоо ба алхам.</item>
    /// </list>
    /// Ø = 0 бол автомат: үндсэн / диагональ — торноос нэг шат том, хийцийн — торны Ø (16-аас ихгүй).
    /// </summary>
    public sealed class BbWallOpeningSettings
    {
        public string Name = "Стандарт";
        /// <summary>[0] = тал 1 (дээд), [1] = тал 2 (баруун), [2] = тал 3 (доод), [3] = тал 4 (зүүн).</summary>
        public bool[] Sides = { true, true, true, true };

        public bool ConsOn = true;
        public int ConsD;
        public double ConsL;
        /// <summary>«U» = П саваа (шулуун хөл), «C» = П саваа хөлийн үзүүрт дэгээтэй.</summary>
        public string ConsShape = "U";
        /// <summary>Дэгээний өнцөг (0 = дэгээгүй, 90, 135, 180) эхлэл / төгсгөлд.</summary>
        public int HookStart, HookEnd;
        public double ConsStep = 200;

        public bool MainOn = true;
        public int MainD;
        public double MainL1 = 40, MainL2 = 40;
        public int MainCount = 2;
        public double MainStep = 50;

        public bool DiagOn;
        public int DiagD;
        public double DiagL1 = 40, DiagL2 = 40;
        public int DiagCount = 1;
        public double DiagStep = 100;

        static readonly int[] Series = { 6, 8, 10, 12, 14, 16, 18, 20, 22, 25, 28, 32, 36, 40 };

        /// <summary>Торны Ø-ээс нэг шат том (Ø40 бол 40).</summary>
        public static int StepUp(int d) { int x = Series.FirstOrDefault(s => s > d); return x > 0 ? x : d; }

        public int MainDia(int meshD) { return MainD > 0 ? MainD : StepUp(meshD); }
        public int DiagDia(int meshD) { return DiagD > 0 ? DiagD : StepUp(meshD); }
        public int ConsDia(int meshD) { return ConsD > 0 ? ConsD : Math.Min(meshD, 16); }

        static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        /// <summary>Нэг мөр (арматурын Comments-д ба тохиргооны файлд): «k=v;k=v…».  Нэрэнд «;» «=» орохгүй.</summary>
        public string Serialize(bool withName = true)
        {
            var kv = new List<string>();
            if (withName) kv.Add("n=" + (Name ?? "").Replace(";", ",").Replace("=", "-").Replace("|", "/"));
            kv.Add("s=" + string.Concat(Sides.Select(b => b ? "1" : "0")));
            kv.Add("c=" + (ConsOn ? 1 : 0) + "," + ConsD + "," + F(ConsL) + "," + ConsShape + "," + HookStart + "," + HookEnd + "," + F(ConsStep));
            kv.Add("m=" + (MainOn ? 1 : 0) + "," + MainD + "," + F(MainL1) + "," + F(MainL2) + "," + MainCount + "," + F(MainStep));
            kv.Add("d=" + (DiagOn ? 1 : 0) + "," + DiagD + "," + F(DiagL1) + "," + F(DiagL2) + "," + DiagCount + "," + F(DiagStep));
            return string.Join(";", kv);
        }

        public static BbWallOpeningSettings Parse(string text)
        {
            var s = new BbWallOpeningSettings();
            if (string.IsNullOrWhiteSpace(text)) return s;
            Func<string, double> D = x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
            Func<string, int> I = x => (int)Math.Round(D(x));
            // «~» нь «;»-тэй адил (gate-ийн мөрөнд «;» түлхүүрийг тусгаарладаг).
            foreach (string part in text.Split(';', '~'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string k = part.Substring(0, eq).Trim(), v = part.Substring(eq + 1).Trim();
                string[] a = v.Split(',');
                switch (k)
                {
                    case "n": s.Name = v; break;
                    case "s": for (int i = 0; i < 4 && i < v.Length; i++) s.Sides[i] = v[i] == '1'; break;
                    case "c":
                        if (a.Length >= 7) { s.ConsOn = a[0] == "1"; s.ConsD = I(a[1]); s.ConsL = D(a[2]); s.ConsShape = a[3] == "C" ? "C" : "U"; s.HookStart = I(a[4]); s.HookEnd = I(a[5]); s.ConsStep = D(a[6]); }
                        break;
                    case "m":
                        if (a.Length >= 6) { s.MainOn = a[0] == "1"; s.MainD = I(a[1]); s.MainL1 = D(a[2]); s.MainL2 = D(a[3]); s.MainCount = I(a[4]); s.MainStep = D(a[5]); }
                        break;
                    case "d":
                        if (a.Length >= 6) { s.DiagOn = a[0] == "1"; s.DiagD = I(a[1]); s.DiagL1 = D(a[2]); s.DiagL2 = D(a[3]); s.DiagCount = I(a[4]); s.DiagStep = D(a[5]); }
                        break;
                }
            }
            return s;
        }

        /// <summary>Утгын хязгаар шалгана; алдаагүй бол null.</summary>
        public string Validate()
        {
            Func<int, bool> dOk = d => d == 0 || (d >= 6 && d <= 40);
            if (!Sides.Any(x => x)) return "Дор хаяж нэг тал сонгоно уу.";
            if (!ConsOn && !MainOn && !DiagOn) return "Хийцийн, үндсэн, диагональ савааны дор хаяж нэгийг идэвхжүүлнэ үү.";
            if (!dOk(ConsD) || !dOk(MainD) || !dOk(DiagD)) return "Диаметр 6…40 мм (0 = автомат).";
            if (ConsOn && (ConsL < 0 || ConsL > 3000 || ConsStep < 50 || ConsStep > 600)) return "Хийцийн саваа: L 0…3000 мм (0 = зоолтын урт), алхам 50…600 мм.";
            if (new[] { HookStart, HookEnd }.Any(h => h != 0 && h != 90 && h != 135 && h != 180)) return "Дэгээ: 0, 90, 135 эсвэл 180°.";
            if (MainOn && (MainL1 < 0 || MainL1 > 150 || MainL2 < 0 || MainL2 > 150 || MainCount < 1 || MainCount > 10 || MainStep < 25 || MainStep > 400)) return "Үндсэн саваа: L1, L2 0…150 ×Φ, тоо 1…10, алхам 25…400 мм.";
            if (DiagOn && (DiagL1 < 5 || DiagL1 > 150 || DiagL2 < 5 || DiagL2 > 150 || DiagCount < 1 || DiagCount > 6 || DiagStep < 25 || DiagStep > 400)) return "Диагональ саваа: L1, L2 5…150 ×Φ, тоо 1…6, алхам 25…400 мм.";
            return null;
        }

        /// <summary>Нэрлэсэн тохиргоонуудын файл (мөр бүр нэг тохиргоо); эхний мөр = сүүлд хэрэглэсэн нэр («last=…»).</summary>
        public static List<BbWallOpeningSettings> LoadPresets(string path, out string last)
        {
            last = null;
            var res = new List<BbWallOpeningSettings>();
            try
            {
                if (File.Exists(path))
                    foreach (string line in File.ReadAllLines(path))
                    {
                        if (line.StartsWith("last=", StringComparison.Ordinal)) { last = line.Substring(5); continue; }
                        if (line.Trim().Length == 0) continue;
                        BbWallOpeningSettings s = Parse(line);
                        if (!res.Any(x => x.Name == s.Name)) res.Add(s);
                    }
            }
            catch { }
            if (res.Count == 0) res.Add(new BbWallOpeningSettings());
            return res;
        }

        public static void SavePresets(string path, IEnumerable<BbWallOpeningSettings> list, string last)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllLines(path, new[] { "last=" + (last ?? "") }.Concat(list.Select(x => x.Serialize())));
            }
            catch { }
        }

        // ---- Геометр (ханын нүүрний локал: t = ханын дагуу, z = өндөр; мм) ----

        /// <summary>
        /// Булангийн диагональ савааны тэнхлэг {t0, z0, t1, z1}: булан <paramref name="corner"/> (0 = зүүн дээд, 1 = баруун дээд, 2 = баруун доод, 3 = зүүн доод)
        /// -аас гадагш (нээлхийгээс холдох 45° чиг) <paramref name="offset"/> зайд, булангийн огтлох шугамын дагуу −L1 … +L2.  Нээлхий рүү ордоггүй.
        /// </summary>
        public static double[] DiagLine(double[] rc, int corner, double offset, double l1, double l2)
        {
            double r2 = Math.Sqrt(0.5);
            double ct = corner == 0 || corner == 3 ? rc[0] : rc[1], cz = corner <= 1 ? rc[3] : rc[2];
            double ot = corner == 0 || corner == 3 ? -1 : 1, oz = corner <= 1 ? 1 : -1;      // гадагш
            double dt = 1, dz = -ot * oz;                                                     // гадагштай перпендикуляр
            double mt = ct + ot * offset * r2, mz = cz + oz * offset * r2;
            return new[] { mt - dt * l1 * r2, mz - dz * l1 * r2, mt + dt * l2 * r2, mz + dz * l2 * r2 };
        }

        /// <summary>Шулуун хэрчмийг тэгш өнцөгт хүрээнд (t0, t1, z0, z1) тайрна; бүхэлдээ гадна бол null.</summary>
        public static double[] Clip(double[] ln, double t0, double t1, double z0, double z1)
        {
            double a0 = 0, a1 = 1, dt = ln[2] - ln[0], dz = ln[3] - ln[1];
            double[] p = { -dt, dt, -dz, dz }, q = { ln[0] - t0, t1 - ln[0], ln[1] - z0, z1 - ln[1] };
            for (int i = 0; i < 4; i++)
            {
                if (Math.Abs(p[i]) < 1e-9) { if (q[i] < 0) return null; continue; }
                double r = q[i] / p[i];
                if (p[i] < 0) a0 = Math.Max(a0, r); else a1 = Math.Min(a1, r);
                if (a0 > a1) return null;
            }
            return new[] { ln[0] + a0 * dt, ln[1] + a0 * dz, ln[0] + a1 * dt, ln[1] + a1 * dz };
        }

        /// <summary>Нээлхийн түлхүүр (арматурын Comments-д): «t0_z0_t1_z1», 10 мм-ээр.</summary>
        public static string Key(double[] rc) { return string.Join("_", rc.Take(4).Select(x => Math.Round(x / 10).ToString("0", CultureInfo.InvariantCulture))); }

        public static double[] ParseKey(string key)
        {
            string[] a = (key ?? "").Split('_');
            if (a.Length != 4) return null;
            var r = new double[4];
            for (int i = 0; i < 4; i++) { if (!double.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out r[i])) return null; r[i] *= 10; }
            return r;
        }

        /// <summary>Хоёр нээлхий нэг (тал бүр ≤ <paramref name="tol"/> мм).</summary>
        public static bool Same(double[] a, double[] b, double tol = 60) { return a != null && b != null && Enumerable.Range(0, 4).All(i => Math.Abs(a[i] - b[i]) <= tol); }
    }
}
