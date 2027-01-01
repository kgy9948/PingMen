using System.Net;
using System.Security.Cryptography;
using ClaNotiNow;
using ClaNotiNow.Core;
using NamuLabs;

static class UnitTests
{
    static int n, bad;
    static void Ok(string name, bool ok) { n++; if (!ok) bad++; Console.WriteLine((ok ? "ok   " : "FAIL ") + name); }
    static async Task<string> Err(Func<Task> f) { try { await f(); return null; } catch (Exception ex) { return ex.Message; } }

    static async Task<int> Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        // ── 업데이트: 이 앱의 릴리스 주소 + 확인 값이 맞을 때만 ──
        const string Good = "https://github.com/kgy9948/PingMen/releases/download/v9.9.9/PingMen.exe";
        Ok("이 앱의 릴리스 주소", UpdateCore.Ours(Good, "PingMen"));
        foreach (var u in new[] { "http://github.com/kgy9948/PingMen/releases/download/v9/PingMen.exe", "https://github.com/someone/PingMen/releases/download/v9/PingMen.exe", "https://github.com/kgy9948/Other/releases/download/v9/PingMen.exe",
            "https://github.com.evil.example/kgy9948/PingMen/releases/download/v9/PingMen.exe", "https://github.com/kgy9948/PingMen/releases/download/../x/PingMen.exe", "https://github.com/kgy9948/PingMen/releases/download/v9/a.exe?x=1", "file:///C:/x.exe", "", null })
            Ok("다른 주소는 거절: " + u, !UpdateCore.Ours(u, "PingMen"));
        var file = RandomNumberGenerator.GetBytes(200000); string sha = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
        using var web = new HttpListener(); int port = new Random().Next(20000, 50000); string root = $"http://127.0.0.1:{port}/"; web.Prefixes.Add(root); web.Start(); int hits = 0;
        _ = Task.Run(async () => { while (web.IsListening) { HttpListenerContext c; try { c = await web.GetContextAsync(); } catch { return; } hits++; c.Response.ContentLength64 = file.Length; await c.Response.OutputStream.WriteAsync(file); c.Response.Close(); } });
        string ver = "0.0." + Random.Shared.Next(1, 1 << 30); bool applied = false;
        var info = new UpdateInfo { App = "PingMen", Version = "0.0.0", Apply = _ => applied = true };
        UpdateRelease Rel(string s, string url = null) => new() { Ver = Version.Parse(ver), Tag = "v" + ver, FileName = "PingMen.exe", FileUrl = url ?? root + "PingMen.exe", Size = file.Length, Sha = s };
        UpdateCore.Read = _ => throw new HttpRequestException("offline");
        Ok("남의 주소의 파일은 받지도 않음", await Err(() => UpdateCore.Download(info, Rel(sha), null, default)) != null && hits == 0);
        UpdateCore.TestFiles = root;
        Ok("확인 값을 어디서도 못 찾으면 받지 않음", await Err(() => UpdateCore.Download(info, Rel(null), null, default)) != null && hits == 0);
        Ok("값이 다르면 지우고 멈춤", await Err(() => UpdateCore.Download(info, Rel(new string('0', 64)), null, default)) != null && hits == 1);
        UpdateCore.Read = u => Task.FromResult(u.Contains("/releases/tags/") ? "{\"assets\":[{\"browser_download_url\":\"" + root + "PingMen.exe\",\"digest\":null}]}" : "{\"repos\":{\"PingMen\":[{\"assets\":[{\"browser_download_url\":\"" + root + "PingMen.exe\",\"digest\":\"sha256:" + sha + "\"}]}]}}");
        var r = Rel(null); string got = null; Ok("값이 빠져 있으면 사이트 목록에서 같은 주소의 값을 찾음", await Err(async () => got = await UpdateCore.Download(info, r, null, default)) == null && File.Exists(got));
        UpdateCore.Install(info, r, got); Ok("맞는 파일은 설치로 넘김", applied); applied = false;
        File.AppendAllText(got, "x"); Ok("받은 뒤 바뀐 파일은 설치하지 않음", await Err(() => { UpdateCore.Install(info, r, got); return Task.CompletedTask; }) != null && !applied);
        r.Sha = null; File.WriteAllBytes(got, file); Ok("값 없이는 설치하지 않음", await Err(() => { UpdateCore.Install(info, r, got); return Task.CompletedTask; }) != null && !applied);
        File.Delete(got); web.Stop();
        Ok("확인 값 모양", UpdateCore.Digest("sha256:" + sha) == sha && UpdateCore.Digest("md5:1") == null && UpdateCore.Digest("sha256:xyz") == null);
        // ── 보내는 모양 ──
        var key = new byte[32]; var a = new Alert { Kind = "sync", Title = "", Live = new() { new LiveItem { Id = "1", S = "세션", At = 5 } }, Day = new DayInfo { D = "2027-01-02", N = 1 } };
        var b = Relay.Open(Relay.Seal(a, key), key); Ok("봉하고 풀기", b.Live[0].S == "세션" && b.Day.N == 1);
        string msg = Relay.Seal(new Alert { Title = "x" }, key); key[0] = 1; Ok("다른 키로는 풀리지 않음", await Err(() => { Relay.Open(msg, key); return Task.CompletedTask; }) != null);
        Ok("보이지 않는 글자", Composer.Clean("a\u202eb\tc\nd") == "ab c\nd" && Composer.Clean("그대로 👍🏽") == "그대로 👍🏽");
        Say.En = true; Ok("영어 시간", Composer.Duration(3700) == "1h 1m"); Say.En = false; Ok("한국어 시간", Composer.Duration(3700) == "1시간 1분");
        var ru = new Rules(); ru.Set("A", "off"); ru.Set("a", "ask"); Ok("프로젝트 규칙은 하나만", ru.Projects.Count == 1 && ru.For("A") == "ask" && ru.For("B") == "all" && ru.For(null) == "all"); ru.Set("A", "all"); Ok("모두로 돌리면 지움", ru.Projects.Count == 0);
        Console.WriteLine($"{n - bad}/{n}"); return bad;
    }
}
