using System;
using System.Security.Cryptography;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>Дотоод сүлжээний лиценз (2026-11-25): гарын үсэг, жагсаалт, хугацаа, офлайн хуулбар.  Түр түлхүүрээр.</summary>
    public static class LicenseTests
    {
        static void Keys(out string priv, out string pub)
        {
            using (RSA rsa = RSA.Create(2048)) { priv = rsa.ToXmlString(true); pub = rsa.ToXmlString(false); }
        }

        static BbLicenseData Sample()
        {
            var d = new BbLicenseData { Company = "MGL", Issued = "2026-11-25", OfflineDays = 7 };
            d.Entries.Add(new BbLicenseEntry { User = "bat", Machine = "PC-07", Name = "Бат" });
            d.Entries.Add(new BbLicenseEntry { User = "*", Machine = "PC-LAB", Name = "Лаборатори" });
            return d;
        }

        [Test]
        public static void SignedListVerifiesAndMatchesUserAndMachine()
        {
            Keys(out string priv, out string pub);
            string text = BbLicense.Sign(Sample(), priv);
            BbLicenseData d = BbLicense.Verify(text, pub, out string err);
            Assert.True(d != null, "verify: " + err);
            Assert.Eq(2, d.Entries.Count);
            Assert.Eq("Бат", d.Entries[0].Name);
            DateTime t = new DateTime(2026, 11, 25);
            Assert.True(BbLicense.Check(d, "BAT", "pc-07", t) == null, "case-insensitive");
            Assert.True(BbLicense.Check(d, "bat", "PC-99", t) != null, "other machine");
            Assert.True(BbLicense.Check(d, "dorj", "PC-LAB", t) == null, "wildcard user");
        }

        [Test]
        public static void TamperedOrForeignKeyIsRejected()
        {
            Keys(out string priv, out string pub);
            Keys(out string priv2, out string _);
            string text = BbLicense.Sign(Sample(), priv);
            object o = BbJson.Parse(text);
            string payload = BbJson.Str(o, "payload", "");
            var forged = Sample(); forged.Entries.Add(new BbLicenseEntry { User = "*", Machine = "*" });
            string tampered = text.Replace(payload, Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(forged.ToJson())));
            Assert.True(BbLicense.Verify(tampered, pub, out _) == null, "tampered payload");
            Assert.True(BbLicense.Verify(BbLicense.Sign(Sample(), priv2), pub, out _) == null, "other key");
            Assert.True(BbLicense.Verify("not json", pub, out string e) == null && e != null, "garbage");
        }

        [Test]
        public static void ExpiryDate()
        {
            var d = Sample(); d.Expires = "2026-12-31";
            Assert.True(BbLicense.Check(d, "bat", "PC-07", new DateTime(2026, 12, 31)) == null, "last day ok");
            Assert.True(BbLicense.Check(d, "bat", "PC-07", new DateTime(2027, 1, 1)) != null, "expired");
        }

        [Test]
        public static void OfflineCacheGraceAndTamper()
        {
            Keys(out string priv, out string pub);
            string text = BbLicense.Sign(Sample(), priv);
            DateTime seen = new DateTime(2026, 11, 25, 3, 0, 0, DateTimeKind.Utc);
            string cache = BbLicense.CacheWrite(text, seen, "guid-1");
            Assert.True(BbLicense.CacheRead(cache, "guid-1", out string back, out DateTime s2), "read");
            Assert.Eq(text, back);
            Assert.True(s2 == seen, "seen");
            Assert.True(!BbLicense.CacheRead(cache, "guid-2", out _, out _), "other machine cache");
            Assert.True(!BbLicense.CacheRead(cache.Replace("2026-11-25", "2026-12-25"), "guid-1", out _, out _), "edited date");
            Assert.True(BbLicense.Grace(seen, seen.AddDays(6.9), 7) == null, "within 7 days");
            Assert.True(BbLicense.Grace(seen, seen.AddDays(7.1), 7) != null, "after 7 days");
            Assert.True(BbLicense.Grace(seen, seen.AddDays(-3), 7) != null, "clock rolled back");
            Assert.Eq(3, BbLicense.DaysLeft(seen, seen.AddDays(4.5), 7));
        }

        [Test]
        public static void EmbeddedPublicKeyLoads()
        {
            using (RSA rsa = RSA.Create()) { rsa.FromXmlString(BbLicense.PublicKeyXml); Assert.Eq(2048, rsa.KeySize); }
            Assert.Eq(64, BbLicense.MachineHash("X").Length);
        }
    }
}
