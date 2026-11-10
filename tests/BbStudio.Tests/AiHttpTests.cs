using System.Text;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class AiHttpTests
    {
        [Test]
        public static void HostWhitelist()
        {
            foreach (string ok in new[] { "127.0.0.1", "127.0.0.1:5007", "localhost", "LOCALHOST:5007", "[::1]", "[::1]:5007" })
                Assert.True(BbAiHttp.HostAllowed(ok), ok);
            // DNS rebinding: хортой домэйн 127.0.0.1 руу заасан ч Host нь өөр.
            foreach (string bad in new[] { "", "evil.com", "evil.com:5007", "127.0.0.1.evil.com", "localhost.evil.com:5007", "127.0.0.2", "[::1]:x", "0.0.0.0" })
                Assert.False(BbAiHttp.HostAllowed(bad), bad);
        }

        [Test]
        public static void Token()
        {
            string t = BbAiHttp.NewToken();
            Assert.Eq(64, t.Length);
            Assert.True(BbAiHttp.TokenOk("Bearer " + t, t));
            Assert.False(BbAiHttp.TokenOk("Bearer " + t.Substring(1), t));
            Assert.False(BbAiHttp.TokenOk(t, t), "Bearer-гүй");
            Assert.False(BbAiHttp.TokenOk("Bearer ", t));
            Assert.False(BbAiHttp.TokenOk("Bearer x", null), "гүүр унтраалттай");
            Assert.False(BbAiHttp.NewToken() == t, "асах бүрт шинэ");
        }

        [Test]
        public static void ParseHead()
        {
            BbAiHttp.Request r = BbAiHttp.ParseHead("POST /tool?x=1 HTTP/1.1\r\nHost: 127.0.0.1:5007\r\nAuthorization: Bearer abc\r\nContent-Length: 12");
            Assert.Eq("POST", r.Method);
            Assert.Eq("/tool", r.Path);
            Assert.Eq("127.0.0.1:5007", r.Host);
            Assert.Eq("Bearer abc", r.Authorization);
            Assert.Eq(12, r.ContentLength);
            Assert.True(BbAiHttp.ParseHead("garbage") == null);
            Assert.True(BbAiHttp.ParseHead("POST /tool HTTP/1.1\r\nContent-Length: -5") == null);
            Assert.Eq("", BbAiHttp.ParseHead("GET /health HTTP/1.1").Host);
        }

        [Test]
        public static void ResponseHasNoCors()
        {
            string s = Encoding.UTF8.GetString(BbAiHttp.Response(401, BbAiHttp.Error("token")));
            Assert.True(s.StartsWith("HTTP/1.1 401 Unauthorized\r\n"));
            Assert.False(s.Contains("Access-Control"));
            Assert.True(s.EndsWith("{\"ok\":false,\"error\":\"token\"}"));
            Assert.True(s.Contains("Content-Length: " + Encoding.UTF8.GetByteCount("{\"ok\":false,\"error\":\"token\"}") + "\r\n"));
        }
    }
}
