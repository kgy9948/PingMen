// 못 보낸 알림: 인터넷이 끊긴 사이 끝난 일도 놓치지 않게 파일로 남겨 두었다가 다시 보냄 (state\outbox, 하루까지)
//   후크는 바로 끝나야 하므로 다시 보내기는 창 없는 "PingMen.exe flush" 가 맡는다: 점점 뜸하게 한 시간까지, 다 보내면 끝남
using System.Runtime.InteropServices;
using System.Text;
using ClaNotiNow.Core;

namespace ClaNotiNow;

public static class Outbox
{
    static string Dir => Path.Combine(Config.StateDir, "state", "outbox");
    const int Max = 50;
    /// <summary>다시 보내기를 기다리는 시간 (초). 마지막 값이 한 시간이 될 때까지 되풀이</summary>
    static readonly int[] Waits = Environment.GetEnvironmentVariable("CLANOTINOW_HOME") is { Length: > 0 } ? new[] { 1, 1, 2 } : new[] { 15, 30, 60, 120, 300 };
    static string[] Files() { try { return Directory.Exists(Dir) ? Directory.GetFiles(Dir, "*.json").Order(StringComparer.Ordinal).ToArray() : Array.Empty<string>(); } catch (IOException) { return Array.Empty<string>(); } }
    public static int Count => Files().Length;

    static void Keep(Alert a)
    {
        Directory.CreateDirectory(Dir);
        string f = Path.Combine(Dir, a.Ts + "_" + Guid.NewGuid().ToString("N")[..6]);
        File.WriteAllText(f + ".tmp", a.ToJson()); File.Move(f + ".tmp", f + ".json");
        foreach (var old in Files().SkipLast(Max)) try { File.Delete(old); } catch (IOException) { }
    }

    /// <summary>보내고, 못 보냈으면 남겨 둠. 남은 것이 있으면 다시 보내기를 시작</summary>
    public static async Task<Relay.Sent> Send(Alert a, Config c)
    {
        string json = a.ToJson(); var r = await Relay.SendAsync(a, c).ConfigureAwait(false);   // 보내면서 글이 줄 수 있어 먼저 적어 둠
        if (!r.Ok && r.Again && a.Kind is not ("sync" or "test")) Keep(Alert.FromJson(json));
        if (Count > 0) Start("flush");
        return r;
    }

    /// <summary>남은 것을 오래된 순서로. 하나라도 못 보내면 거기서 멈춤 (false)</summary>
    public static async Task<bool> Drain(Config c)
    {
        foreach (var f in Files())
        {
            Alert a; try { a = Alert.FromJson(File.ReadAllText(f)); } catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException) { try { File.Delete(f); } catch { } continue; }
            var at = DateTimeOffset.FromUnixTimeMilliseconds(a.Ts).ToLocalTime(); var age = DateTimeOffset.Now - at;
            // 하루가 지났거나, 이미 초기화된 사용량 경고는 보내지 않음
            if (age > TimeSpan.FromHours(24) || a.Kind == "usage" && age > TimeSpan.FromHours(3)) { try { File.Delete(f); } catch { } continue; }
            if (age > TimeSpan.FromMinutes(1)) { string late = Say.T($"연결이 끊겨 늦게 보냄 ({at:HH:mm} 소식)", $"Sent late after a lost connection (from {at:HH:mm})"); a.How = string.IsNullOrEmpty(a.How) ? late : a.How + " · " + late; }
            if (a.Live != null) a.Live = c.Rules.Live ? Program.NewTracker().Live(c.Rules, Program.NewLedger()) : null;
            var r = await Relay.SendAsync(a, c).ConfigureAwait(false);
            if (r.Again) return false;
            try { File.Delete(f); } catch { }
            Log.Write($"{a.Kind,-5} {r.Text} ({Say.T("다시 보냄", "resent")}) · {a.Title}");
        }
        return true;
    }

    // ── 지금 하는 일: 조용한 소식은 하루에 이만큼만 (공개 중계 서버는 하루에 받는 개수가 정해져 있어, 진짜 알림 몫을 남겨 둠) ──
    public const int LiveMax = 100;
    public static bool LiveBudget()
    {
        string f = Path.Combine(Config.StateDir, "state", "live-count.txt"), today = DateTime.Now.ToString("yyyyMMdd"); int n = 0;
        try { var p = File.ReadAllText(f).Split(' '); if (p[0] == today) int.TryParse(p[1], out n); } catch { }
        if (n >= LiveMax) return false;
        try { Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, today + " " + (n + 1)); } catch (IOException) { }
        return true;
    }

    // ── 창 없는 뒤 작업 ──
    static string StopName => @"Local\ClaNotiNow.flush.stop" + Config.Tag;
    /// <summary>기다리는 다시 보내기를 끝냄 (exe 를 바꾸거나 지우기 전에: 켜져 있으면 파일을 못 바꿈)</summary>
    public static void StopWaiting() { if (EventWaitHandle.TryOpenExisting(StopName, out var e)) using (e) { e.Set(); Thread.Sleep(500); } }

    /// <summary>"flush [live]": live = 지금 하는 일 목록을 먼저 보냄. 그다음 남은 것을 한 시간까지 다시 보내 봄</summary>
    public static int Flush(bool live)
    {
        var c = Config.Load();
        if (live && c.Rules.Live && LiveBudget())
        {
            var a = new Alert { Kind = "sync", Live = Program.NewTracker().Live(c.Rules, Program.NewLedger()), Day = Program.NewLedger().Day(DateTime.Now) };
            Relay.SendAsync(a, c).GetAwaiter().GetResult();
        }
        if (Count == 0) return 0;
        using var one = new Mutex(false, @"Local\ClaNotiNow.flush" + Config.Tag);
        try { if (!one.WaitOne(0)) return 0; } catch (AbandonedMutexException) { }   // 이미 다른 것이 보내는 중
        try
        {
            using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName);
            var end = DateTime.UtcNow.AddHours(1);
            for (int i = 0; ; i++)
            {
                if (Drain(Config.Load()).GetAwaiter().GetResult() && Count == 0) return 0;
                if (DateTime.UtcNow > end || i == 0 && Trim() || stop.WaitOne(TimeSpan.FromSeconds(Waits[Math.Min(i, Waits.Length - 1)]))) return 1;
            }
        }
        finally { try { one.ReleaseMutex(); } catch (ApplicationException) { } }
    }
    /// <summary>오래 기다리는 동안 메모리를 돌려줌</summary>
    static bool Trim() { GC.Collect(2, GCCollectionMode.Aggressive, true, true); SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1); return false; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO { public int cb; public string r, desktop, title; public int x, y, cx, cy, cc, cl, fill, flags; public short show, r2; public IntPtr r3, hin, hout, herr; }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hp, ht; public int pid, tid; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr h, nint min, nint max);

    /// <summary>자신을 창 없이 따로 켬. 후크의 입출력을 물려주지 않음: 물려주면 Claude Code 가 그것까지 끝나기를 기다림</summary>
    public static void Start(string args)
    {
        try
        {
            string exe = Environment.ProcessPath; var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            const uint NoWindow = 0x08000000, Breakaway = 0x01000000;
            foreach (uint extra in new[] { Breakaway, 0u })   // 후크를 부른 쪽의 작업 묶음이 허락하면 따로
                if (CreateProcessW(exe, new StringBuilder("\"" + exe + "\" " + args), 0, 0, false, NoWindow | extra, 0, Config.StateDir, ref si, out var pi)) { CloseHandle(pi.hp); CloseHandle(pi.ht); return; }
        }
        catch (Exception ex) { Log.Write("flush: " + ex.Message); }
    }
}
