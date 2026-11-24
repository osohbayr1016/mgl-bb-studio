using System;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using MglBb.Infra;

namespace MglBb
{
    /// <summary>
    /// «MGL ББ» — тусдаа ribbon таб.  Үндсэн MGL plugin-ий табыг («MGL») ХӨНДӨХГҮЙ.  OnStartup юу ч уншихгүй; ЦОРЫН ГАНЦ байнгын event =
    /// «Устгалтын анхааруулга» (<see cref="RevitSide.BbDeleteWatch"/>) — бусад нь товч дарах хүртэл Revit-ийн ажилд оролцохгүй.
    /// </summary>
    public sealed class App : IExternalApplication
    {
        public const string TabName = "MGL ББ";
        internal static string AssemblyPath;
        internal static UIControlledApplication Ui;

        public Result OnStartup(UIControlledApplication application)
        {
            Ui = application;
            Core.BbBarLayoutStyle.Loader = BbStore.LoadBarLayouts;   // зөвхөн оноолт — файлыг анх хэрэг болоход уншина
            AssemblyPath = Assembly.GetExecutingAssembly().Location;
            try
            {
                try { application.CreateRibbonTab(TabName); }
                catch (Autodesk.Revit.Exceptions.ArgumentException) { /* таб аль хэдийн бий */ }

                // Бүтэц, дүрс, тайлбар — Infra/RibbonLayout.cs (нэг газар).  Том товч = үндсэн үйлдэл, 2–3 давхар жижиг = туслах.
                // «Устгалтын түүх» товч хэрэглэгчийн хүсэлтээр хасагдсан (2026-11-10) — Delete-ийн анхааруулга (BbDeleteWatch) хэвээр ажиллана.
                foreach (RibbonLayout.Panel p in RibbonLayout.Build())
                {
                    RibbonPanel panel = application.CreateRibbonPanel(TabName, p.Title);
                    foreach (RibbonLayout.Item it in p.Items)
                    {
                        try
                        {
                            if (it.Split)
                            {
                                var sb = (SplitButton)panel.AddItem(new SplitButtonData(it.SplitName, it.SplitText));
                                sb.IsSynchronizedWithCurrentItem = true;   // сүүлд сонгосон систем товч дээр харагдана
                                foreach (RibbonLayout.Btn b in it.Buttons) sb.AddPushButton(Data(b, p, false));
                            }
                            else if (it.Large) panel.AddItem(Data(it.Buttons[0], p, false));
                            else if (it.Buttons.Length == 2) panel.AddStackedItems(Data(it.Buttons[0], p, true), Data(it.Buttons[1], p, true));
                            else panel.AddStackedItems(Data(it.Buttons[0], p, true), Data(it.Buttons[1], p, true), Data(it.Buttons[2], p, true));
                        }
                        catch (Exception ex)
                        {
                            // Нэг товч бүтэлгүйтвэл бусдыг саатуулахгүй.
                            try { File.AppendAllText(Path.Combine(Paths.Root, "startup-error.txt"), DateTime.Now.ToString("o") + " ribbon " + it.Buttons[0].Name + " " + ex.Message + Environment.NewLine); }
                            catch { }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Ribbon үүсгэж чадсангүй — Revit-ийг саатуулахгүй, үндсэн plugin-д нөлөөлөхгүй.
                try { File.AppendAllText(Path.Combine(Paths.Root, "startup-error.txt"), DateTime.Now.ToString("o") + " " + ex + Environment.NewLine); }
                catch { }
            }
            // Хоёр дахь байнгын event: дагагчтай Stair өөрчлөгдөхөд ББ шатыг шинэчлэх (дагагчгүй загварт юу ч хийхгүй).
            try { RevitSide.BbStairFollow.Init(application); } catch { }
            try { RevitSide.BbDeleteWatch.Init(application); }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Paths.Root, "startup-error.txt"), DateTime.Now.ToString("o") + " " + ex + Environment.NewLine); }
                catch { }
            }
            // «AI гүүр»-ийг товчгүй асаах — ЗӨВХӨН тэр процессын орчны хувьсагч MGL_BB_AI_BRIDGE=1 үед (хэрэглэгч 2026-11-11: «миний оролцоогүй
            // гаргаж оруулаад» — Revit-ийг дахин асаахад гүүр асах ёстой).  Бусад Revit-д (хувьсагчгүй) анхдагчаар унтраалттай хэвээр.
            try { if (Environment.GetEnvironmentVariable("MGL_BB_AI_BRIDGE") == "1") BbAiBridge.Start(); }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Paths.Root, "startup-error.txt"), DateTime.Now.ToString("o") + " ai-bridge " + ex.Message + Environment.NewLine); }
                catch { }
            }
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            try { if (BbAiBridge.Running) BbAiBridge.Stop(); } catch { }
            return Result.Succeeded;
        }

        private static PushButtonData Data(RibbonLayout.Btn b, RibbonLayout.Panel p, bool small)
        {
            return new PushButtonData(b.Name, small ? b.Short : b.Text, AssemblyPath, b.Command)
            {
                ToolTip = b.Tip,
                LargeImage = Icons.Draw(b.Icon, 32, p.Color, b.Letter),
                Image = Icons.Draw(b.Icon, 16, p.Color, b.Letter),
            };
        }
    }

    internal static class Paths
    {
        public static string Root
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MGL", "BbStudio");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }
    }
}
