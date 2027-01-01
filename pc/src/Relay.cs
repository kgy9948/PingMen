// 폰 앱으로 보내기: 알림 JSON → 압축(deflate) → AES-256-GCM 암호화 → ntfy 서버의 비밀 토픽에 POST
// 중계 서버(기본 ntfy.sh)는 암호문만 보게 된다. 키는 PC 와 폰(QR 로 옮긴 페어링 코드)에만 있다.
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using ClaNotiNow.Core;

namespace ClaNotiNow;

public static class Relay
{
    const int MaxPacked = 2900;   // ntfy 메시지 한도 4096 바이트 안에 base64 가 들어가도록
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    static Relay() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("PingMen/" + Program.Version);

    public static string Seal(Alert a, byte[] key)
    {
        // 중계 서버는 4096 바이트가 넘는 글을 첨부 파일로 바꿔 버려 폰에 아무것도 뜨지 않는다 → 덜 중요한 것부터 줄여 꼭 들어가게
        Composer.Tidy(a);
        byte[] packed = Pack(a.ToJson());
        bool Big() { packed = Pack(a.ToJson()); return packed.Length > MaxPacked; }
        for (int cut = a.Detail?.Length ?? 0; packed.Length > MaxPacked && cut > 0;)
        {
            cut = cut > 400 ? cut * 2 / 3 : 0;
            a.Detail = cut > 0 ? Composer.Cut(a.Detail, cut) : null;
            Big();
        }
        if (packed.Length > MaxPacked) { a.Files = null; a.Body = Composer.Cut(a.Body, 300); Big(); }
        for (int n = 120; packed.Length > MaxPacked && n >= 15; n /= 2)
        {
            a.Body = Composer.Cut(a.Body, n * 2); a.Ask = Composer.Cut(a.Ask, n * 2); a.How = Composer.Cut(a.How, n); a.Title = Composer.Cut(a.Title, n); a.Session = Composer.Cut(a.Session, n); a.Project = Composer.Cut(a.Project, n);
            a.Options = a.Options?.Select(x => Composer.Cut(x, n / 2)).ToList(); a.Followups = a.Followups?.Take(3).Select(x => Composer.Cut(x, n / 2)).ToList();
            Big();
        }

        byte[] nonce = RandomNumberGenerator.GetBytes(12), tag = new byte[16], ct = new byte[packed.Length];
        using (var gcm = new AesGcm(key, 16)) gcm.Encrypt(nonce, packed, ct, tag, Encoding.ASCII.GetBytes("cn1"));
        var all = new byte[12 + ct.Length + 16];
        nonce.CopyTo(all, 0); ct.CopyTo(all, 12); tag.CopyTo(all, 12 + ct.Length);
        return "cn1." + B64Url(all);
    }

    public static Alert Open(string msg, byte[] key)
    {
        if (!msg.StartsWith("cn1.")) throw new FormatException(Say.T("PingMen 메시지가 아닙니다", "Not a PingMen message"));
        byte[] all = FromB64Url(msg[4..]);
        byte[] nonce = all[..12], tag = all[^16..], ct = all[12..^16], pt = new byte[ct.Length];
        using (var gcm = new AesGcm(key, 16)) gcm.Decrypt(nonce, ct, tag, pt, Encoding.ASCII.GetBytes("cn1"));
        using var inf = new DeflateStream(new MemoryStream(pt), CompressionMode.Decompress);
        using var sr = new StreamReader(inf, Encoding.UTF8);
        return Alert.FromJson(sr.ReadToEnd());
    }

    static byte[] Pack(string json)
    {
        var ms = new MemoryStream();
        using (var d = new DeflateStream(ms, CompressionLevel.SmallestSize, true)) { var b = Encoding.UTF8.GetBytes(json); d.Write(b, 0, b.Length); }
        return ms.ToArray();
    }

    /// <summary>보낸 결과. Again = 잠시 뒤 다시 보내면 될 일 (인터넷 · 서버 문제)</summary>
    public readonly record struct Sent(bool Ok, bool Again, string Text);

    public static async Task<Sent> SendAsync(Alert a, Config c)
    {
        if (!c.Paired) return new(false, false, Say.T("폰이 연결되어 있지 않습니다", "No phone is connected"));
        string url = c.Server.TrimEnd('/') + "/" + c.Topic;
        try
        {
            a.Sent = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var body = new StringContent(Seal(a, c.KeyBytes), Encoding.ASCII, "text/plain");
            using var res = await Http.PostAsync(url, body).ConfigureAwait(false);
            int code = (int)res.StatusCode;
            if (res.IsSuccessStatusCode) return new(true, false, Say.T("보냄", "Sent"));
            return code == 429 ? new(false, true, Say.T("중계 서버가 오늘은 더 받지 않습니다 (보낼 수 있는 개수를 넘음)", "The relay server takes no more messages right now (over its limit)"))
                : new(false, code >= 500 || code == 408, Say.T($"중계 서버가 받지 않았습니다 (HTTP {code})", $"The relay server did not accept it (HTTP {code})"));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { return new(false, true, Say.T("중계 서버에 연결하지 못했습니다", "Could not reach the relay server")); }
    }

    public static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static byte[] FromB64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s + new string('=', (4 - s.Length % 4) % 4));
    }
}
