using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using MglBb.Core;

namespace MglBb.LicenseAdmin
{
    /// <summary>
    /// genkey &lt;key.xml&gt;                       — шинэ олгогчийн түлхүүр (нийтийн түлхүүрийг BbLicense.PublicKeyXml-д хуулна)
    /// sign &lt;users.json&gt; &lt;key.xml&gt; &lt;out.lic&gt;  — жагсаалтад гарын үсэг зурах (issued = өнөөдөр)
    /// show &lt;bb.lic&gt; [pub.xml]                — файлыг шалгаж жагсаалтыг хэвлэх
    /// whoami                                   — энэ компьютерын хэрэглэгч / компьютерын нэр
    /// users.json: {"company":"…","offlineDays":7,"expires":"","entries":[{"user":"bat","machine":"PC-07","name":"Бат"}]}
    /// </summary>
    internal static class Program
    {
        static int Main(string[] a)
        {
            Console.OutputEncoding = Encoding.UTF8;
            try
            {
                string cmd = a.Length > 0 ? a[0].ToLowerInvariant() : "";
                if (cmd == "genkey" && a.Length == 2)
                {
                    if (File.Exists(a[1])) { Console.Error.WriteLine("Түлхүүр аль хэдийн байна — дарж бичихгүй: " + a[1]); return 2; }
                    using (RSA rsa = RSA.Create(2048))
                    {
                        File.WriteAllText(a[1], rsa.ToXmlString(true));
                        File.WriteAllText(Path.ChangeExtension(a[1], ".pub.xml"), rsa.ToXmlString(false));
                        Console.WriteLine(rsa.ToXmlString(false));
                    }
                    return 0;
                }
                if (cmd == "sign" && a.Length == 4)
                {
                    BbLicenseData d = BbLicenseData.FromJson(File.ReadAllText(a[1], Encoding.UTF8));
                    d.Product = BbLicenseData.ProductId;
                    d.Issued = DateTime.Today.ToString("yyyy-MM-dd");
                    string text = BbLicense.Sign(d, File.ReadAllText(a[2]));
                    if (BbLicense.Verify(text, BbLicense.PublicKeyXml, out string err) == null) { Console.Error.WriteLine("Гарын үсэг програмын нийтийн түлхүүртэй таарахгүй: " + err); return 3; }
                    File.WriteAllText(a[3], text, new UTF8Encoding(false));
                    Console.WriteLine("OK " + d.Entries.Count + " мөр → " + a[3]);
                    return 0;
                }
                if (cmd == "show" && (a.Length == 2 || a.Length == 3))
                {
                    string pub = a.Length == 3 ? File.ReadAllText(a[2]) : BbLicense.PublicKeyXml;
                    BbLicenseData d = BbLicense.Verify(File.ReadAllText(a[1], Encoding.UTF8), pub, out string err);
                    if (d == null) { Console.Error.WriteLine("БУРУУ: " + err); return 3; }
                    Console.WriteLine("Компани: " + d.Company + "   олгосон: " + d.Issued + "   дуусах: " + (string.IsNullOrEmpty(d.Expires) ? "хугацаагүй" : d.Expires) + "   офлайн: " + d.OfflineDays + " хоног");
                    foreach (BbLicenseEntry e in d.Entries) Console.WriteLine("  " + e.User + " @ " + e.Machine + "   " + e.Name);
                    return 0;
                }
                if (cmd == "whoami")
                {
                    Console.WriteLine("user=" + Environment.UserName + "  machine=" + Environment.MachineName);
                    return 0;
                }
                Console.Error.WriteLine("Хэрэглээ: genkey <key.xml> | sign <users.json> <key.xml> <out.lic> | show <bb.lic> [pub.xml] | whoami");
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Алдаа: " + ex.Message);
                return 9;
            }
        }
    }
}
