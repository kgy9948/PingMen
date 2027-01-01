// ClaNotiNow: Claude Code 가 일을 마치면 폰으로 알림
//   ClaNotiNow.exe            설정 창 (페어링 QR · 후크 설치 · 알림 규칙 · 테스트)
//   ClaNotiNow.exe hook       Claude Code 후크 (stdin 으로 이벤트 JSON) → 필요하면 폰으로 보냄. 늘 0 으로 끝남
//   ClaNotiNow.exe test       테스트 알림 한 건 보내기
//   ClaNotiNow.exe done [내용]              '모든 작업이 끝났을 때' 알림을 지금 보내기
//   ClaNotiNow.exe alldone [on|off|text <띄울 말>|text --reset]   그 알림 켜기 · 끄기 · 말 바꾸기 (아무것도 없으면 지금 설정)
//   PingMen.exe today [날짜] [--json]       하루 정리: 그날 Claude 가 한 일
//   PingMen.exe flush [live]                (안에서 씀) 못 보낸 알림 다시 보내기 · 지금 하는 일 보내기
//   ClaNotiNow.exe mode installed|portable|decknow   실행 방식 바꾸기 (창 없이)
//   ClaNotiNow.exe uninstall  설치형 제거 ('설정 › 앱'의 제거 버튼이 부름)
//   ClaNotiNow.exe decode <메시지>   (개발용) 암호문을 풀어 JSON 으로 출력
using System.Reflection;
using System.Text;
using ClaNotiNow.Core;

namespace ClaNotiNow;

public static class Program
{
    public static string Version => Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";
    public const string Marker = "PingMen";

    /// <summary>후크가 가리키는 설치 위치 (다운로드 폴더에서 실행해도 여기로 복사해 둠)</summary>
    public static string InstallPath => Path.Combine(InstallDir, "PingMen.exe");
    /// <summary>이름이 바뀌기 전에 설치한 폴더가 있으면 그 자리 그대로 (후크 · 바로 가기가 가리키던 곳)</summary>
    static string InstallDir
    {
        get
        {
            string p = Path.Combine(Config.Folder(Environment.SpecialFolder.LocalApplicationData), "Programs"), old = Path.Combine(p, "ClaNotiNow"), now = Path.Combine(p, "PingMen");
            return File.Exists(Path.Combine(old, "ClaNotiNow.exe")) || File.Exists(Path.Combine(old, "PingMen.exe")) ? old : now;
        }
    }
    /// <summary>옛 이름의 설치된 exe. 이미 열려 있는 Claude Code 세션의 후크가 이 이름을 부르므로 새 버전의 사본으로 며칠 남겨 둠</summary>
    public static string OldInstallPath => Path.Combine(InstallDir, "ClaNotiNow.exe");

    [STAThread]
    public static int Main(string[] args) => args.Length == 0 ? Rest(args) : args[0].ToLowerInvariant() switch
    {
        // Claude Code 가 하루에도 수백 번 부르는 것들. 창 코드(WinForms)를 아예 읽지 않도록 여기서 갈라진다: 켜지는 시간 · 메모리가 크게 줄어듦
        "hook" => Hook(), "statusline" => StatusLine(), "flush" => Outbox.Flush(args.Contains("live")),
        _ => Rest(args),
    };

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Rest(string[] args)
    {
        // 옛 이름의 exe 로 창을 열면 새 exe 로 (후크 · 명령은 이 이름으로도 그대로 처리)
        if (args.Length == 0 && NowKit.Renamed.Handover(args, "PingMen", new[] { "ClaNotiNow" }, out _)) return 0;
        string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        switch (cmd)
        {
            case "status" when args.Skip(1).All(x => x == "--json"): return Status(args.Contains("--json"));
            case "test": return args.Contains("--json") ? TestJson() : Test();
            case "done": { var c = Config.Load(); return Send(Composer.AllDoneNow(c.Rules, string.Join(" ", args.Skip(1)))); }
            case "today": return Today(args.Skip(1).ToArray());
            case "alldone": return AllDone(args.Skip(1).ToArray());
            case "apply-update": return ApplyUpdate(args);
            case "mode": return SetMode(args.Length > 1 ? args[1].ToLowerInvariant() : "");
            case "uninstall": return Uninstall(args.Contains("--quiet"));
            case "decode": return Decode(args.Length > 1 ? args[1] : Console.In.ReadToEnd());
            case "send":      // (개발용) stdin 의 알림 JSON 을 그대로 보냄 (데모 · 시험)
            {
                var a = Alert.FromJson(new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)).ReadToEnd());
                var r = Relay.SendAsync(a, Config.Load()).GetAwaiter().GetResult();
                Log.Write($"{a.Kind,-5} {r.Text} · {a.Title}");
                return r.Ok ? 0 : 1;
            }
            case "shot":      // (개발용) 설정 창을 화면 밖에서 그려 PNG 로 저장
            {
                ApplicationConfiguration.Initialize();
                ApplyTheme(args.Length > 3 ? args[3] : Config.Load().Theme);
                if (args.Length > 4) { var c = Config.Load(); c.Lang = args[4]; c.Save(); c.ApplyLang(); }
                ReopenPage = args.Length > 2 ? args[2] : null;
                using var f = new MainForm { StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-4000, -4000), ShowInTaskbar = false };
                if (args.Length > 5) f.ClientSize = new System.Drawing.Size(int.Parse(args[5].Split('x')[0]), int.Parse(args[5].Split('x')[1]));
                f.Show(); Application.DoEvents(); Thread.Sleep(300); if (args.Contains("end")) f.ScrollEnd(); Application.DoEvents();
                using var bmp = new System.Drawing.Bitmap(f.Width, f.Height);
                f.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
                return 0;
            }
            case "shot-setup":   // (개발용) 처음 설정 마법사의 한 단계를 화면 밖에서 그려 PNG 로: shot-setup <png> <단계 0~5> [테마]
            {
                ApplicationConfiguration.Initialize();
                var cfg = Config.Load();
                ApplyTheme(args.Length > 3 ? args[3] : cfg.Theme);
                if (args.Length > 4) { cfg.Lang = args[4]; cfg.ApplyLang(); }
                using var f = new SetupForm(cfg, RunMode.Current(cfg), true) { StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-4000, -4000), ShowInTaskbar = false };
                f.Show(); f.ShowStep(args.Length > 2 ? int.Parse(args[2]) : 0);
                Application.DoEvents(); Thread.Sleep(300); Application.DoEvents();
                using var bmp = new System.Drawing.Bitmap(f.Width, f.Height);
                f.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
                return 0;
            }
            case "preview":   // (개발용) transcript 하나로 만든 알림을 보내지 않고 출력
            {
                Console.OutputEncoding = Encoding.UTF8;
                var t = Transcript.Read(args[1]);
                int dur = t.Start is { } s && t.End is { } e ? (int)(e - s).TotalSeconds : 0;
                Console.WriteLine(Composer.FromTurn(t, null, dur, true).ToJson());
                return 0;
            }
        }
        ApplicationConfiguration.Initialize();
        using var window = new Mutex(true, WindowMutex, out _);
        if (Environment.GetEnvironmentVariable("CLANOTINOW_HOME") is not { Length: > 0 })
        {
            RunMode.FromOldName();
            NowKit.Renamed.Settle("PingMen", new[] { "ClaNotiNow" }, Config.IsPortable ? new (string, string)[0] : Config.Moved(), RunMode.OldExeInUse, Log.Write);
        }
        while (true)
        {
            ApplyTheme(Config.Load().Theme);
            var form = new MainForm();
            Application.Run(form);
            if (!form.RestartRequested) break;   // 테마를 바꾸면 새 테마로 창을 다시 연다
        }
        return 0;
    }

    /// <summary>창 테마: system(Windows 설정 따라가기) · dark · light</summary>
    static void ApplyTheme(string theme)
    {
        Pal.Cur = Pal.For(theme);   // 심플 라이트 · 심플 다크 (Now 앱 공통)
        Application.SetColorMode(Pal.Cur.Dark ? SystemColorMode.Dark : SystemColorMode.Classic);   // 스크롤바 · 입력 칸 · 대화 상자
    }

    /// <summary>테마를 바꿔 창을 다시 열 때 보여 줄 페이지</summary>
    public static string ReopenPage;

    static int SetMode(string m)
    {
        var c = Config.Load();
        try
        {
            switch (m)
            {
                case RunMode.Installed: RunMode.ToInstalled(c); break;
                case RunMode.Portable: RunMode.ToPortable(c); break;
                case RunMode.DeckNow: case "tapdeck":
                    if (RunMode.ProbeDeckNow().GetAwaiter().GetResult() != "ok") { Console.Error.WriteLine(Say.T("TapDeck 이 꺼져 있거나 플러그인이 없는 버전입니다", "TapDeck is not running, or this version has no plugin")); return 2; }
                    RunMode.ToDeckNow(c); break;
                default: Console.Error.WriteLine("mode installed|portable|tapdeck"); return 1;
            }
            Console.WriteLine(Say.T("실행 방식: ", "Runs as: ") + RunMode.Label(m) + Say.T(" · 후크 ", " · hooks ") + HookSetup.Installed(m == RunMode.DeckNow ? RunMode.DeckMarker : Marker) + "/" + HookSetup.Events.Length
                + " · statusLine " + HookSetup.StatusLine(m == RunMode.DeckNow ? RunMode.DeckMarker : Marker));
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    static int Uninstall(bool quiet)
    {
        if (!quiet)
        {
            ApplicationConfiguration.Initialize(); Config.Load();
            if (MessageBox.Show(Say.T("PingMen 을 제거할까요?\n\nClaude Code 후크와 설정 · 기록을 지웁니다. 폰 앱은 폰에서 따로 지워 주세요.", "Remove PingMen?\n\nThis removes the Claude Code hooks, settings and history. Remove the phone app on the phone."), Say.T("PingMen 제거", "Remove PingMen"),
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 1;
        }
        try { RunMode.Uninstall(); }
        catch (Exception ex) { if (!quiet) MessageBox.Show(Say.T("제거하지 못했습니다: ", "Could not remove it: ") + ex.Message, "PingMen"); return 1; }
        if (!quiet) MessageBox.Show(Say.T("제거했습니다.", "PingMen was removed."), "PingMen");
        return 0;
    }

    /// <summary>
    /// 업데이트 적용: 받은 새 파일이 "apply-update 〈옛 창 pid〉 〈옛 실행 파일〉" 로 실행된다.
    /// 옛 창이 닫히길 기다렸다가 옛 실행 파일과 후크 설치 위치(있으면)를 자기 자신으로 덮어쓰고, 새 버전 창을 연다.
    /// 후크가 마침 실행 중이면 파일이 잠겨 있을 수 있어 몇 번 다시 해 본다.
    /// </summary>
    static int ApplyUpdate(string[] args)
    {
        string me = Environment.ProcessPath ?? Application.ExecutablePath;
        try
        {
            if (args.Length > 1 && int.TryParse(args[1], out int pid))
                try { using var p = System.Diagnostics.Process.GetProcessById(pid); p.WaitForExit(15000); } catch { }
            var targets = new List<string>();
            // 새 이름으로 놓고, 옛 이름의 exe 가 있던 자리에는 그것도 새 버전으로 (후크 · 바로 가기가 아직 그 이름을 부름)
            void Add(string f) { if (!targets.Contains(f, StringComparer.OrdinalIgnoreCase)) targets.Add(f); }
            if (args.Length > 2)
            {
                string was = Path.GetFullPath(args[2]);
                if (Path.GetFileName(was).Equals("ClaNotiNow.exe", StringComparison.OrdinalIgnoreCase)) Add(Path.Combine(Path.GetDirectoryName(was)!, "PingMen.exe"));
                Add(was);
            }
            if (File.Exists(OldInstallPath)) { Add(InstallPath); Add(OldInstallPath); }
            else if (File.Exists(InstallPath)) Add(InstallPath);
            string open = null; Outbox.StopWaiting();
            foreach (var t in targets)
            {
                if (string.Equals(t, me, StringComparison.OrdinalIgnoreCase)) continue;
                for (int i = 0; ; i++)
                {
                    try { File.Copy(me, t, true); open ??= t; break; }
                    catch (IOException) when (i < 40) { Thread.Sleep(250); }
                    catch (UnauthorizedAccessException) when (i < 40) { Thread.Sleep(250); }
                }
            }
            Log.Write(Say.T($"업데이트 {Version} 설치 · ", $"Installed update {Version} · ") + string.Join(", ", targets));
            if (Environment.GetEnvironmentVariable("CLANOTINOW_HOME") is not { Length: > 0 }) RunMode.FromOldName(open);
            if (!args.Contains("no-open")) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(open ?? me) { UseShellExecute = false });
            return 0;
        }
        catch (Exception ex)
        {
            Log.Write(Say.T("업데이트 오류 ", "Update error: ") + ex.Message);
            ApplicationConfiguration.Initialize(); try { Config.Load(); } catch { }
            MessageBox.Show(Say.T("업데이트를 마치지 못했습니다: ", "The update did not finish: ") + ex.Message + Say.T("\n\nPingMen 을 다시 열어 업데이트를 한 번 더 눌러 주세요.", "\n\nPlease open PingMen again and run the update once more."), "PingMen");
            return 1;
        }
    }

    static int Hook()
    {
        string raw = "";
        try
        {
            using (var stdin = Console.OpenStandardInput())
            using (var sr = new StreamReader(stdin, new UTF8Encoding(false)))
                raw = sr.ReadToEnd();
            var h = HookInput.Parse(raw);
            var cfg = Config.Load();
            List<Alert> alerts;
            using (Lock()) alerts = Composer.OnHook(h, cfg.Rules, NewTracker(), NewLedger());
            foreach (var a in alerts)
            {
                if (a.Kind == "sync") { Outbox.Start("flush live"); continue; }   // '지금 하는 일'은 뒤에서: 인터넷이 느려도 Claude 를 기다리게 하지 않음
                var r = Outbox.Send(a, cfg).GetAwaiter().GetResult();
                Log.Write($"{a.Kind,-5} {r.Text} · {a.Title} · {Composer.Cut(a.Body, 80)}");
            }
        }
        catch (Exception ex)
        {
            Log.Write(Say.T("오류 ", "Error ") + ex.GetType().Name + ": " + ex.Message);
        }
        return 0;   // 알림이 실패해도 Claude 작업은 막지 않는다
    }

    public static Tracker NewTracker() => new(Path.Combine(Config.StateDir, "state"));
    public static Ledger NewLedger() => new(Config.StateDir);

    /// <summary>여러 세션의 후크가 동시에 돌 때 상태 파일을 한 번에 하나씩만 고치도록</summary>
    static IDisposable Lock()
    {
        var m = new Mutex(false, @"Local\ClaNotiNow.state" + Config.Tag);
        try { m.WaitOne(TimeSpan.FromSeconds(5)); } catch (AbandonedMutexException) { }
        return new Releaser(m);
    }
    sealed class Releaser(Mutex m) : IDisposable { public void Dispose() { try { m.ReleaseMutex(); } catch { } m.Dispose(); } }

    /// <summary>Claude Code statusline: 사용량을 기록 · 알리고, 짧은 상태 한 줄을 출력한다</summary>
    static int StatusLine()
    {
        try
        {
            string raw;
            using (var sr = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false))) raw = sr.ReadToEnd();
            var status = System.Text.Json.Nodes.JsonNode.Parse(raw) as System.Text.Json.Nodes.JsonObject;
            var cfg = Config.Load();
            List<Alert> alerts;
            using (Lock()) alerts = UsageWatch.OnStatus(status, cfg.Rules, Config.StateDir);
            var u = UsageWatch.Parse(status);
            var o = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            o.Write(u != null ? "🔔 " + UsageWatch.Line(u) : "🔔 PingMen");
            o.Flush();
            foreach (var a in alerts)
            {
                var r = Outbox.Send(a, cfg).GetAwaiter().GetResult();
                Log.Write($"{a.Kind,-5} {r.Text} · {a.Title} {UsageWatch.Line(a.Usage)}");
            }
        }
        catch (Exception ex) { Log.Write(Say.T("statusline 오류 ", "statusline error: ") + ex.Message); }
        return 0;
    }

    public static Alert TestAlert() => new()
    {
        Kind = "test", Title = Say.T("🔔 PingMen 테스트", "🔔 PingMen test"), Session = Say.T("테스트", "Test"),
        Body = Say.T($"{Environment.MachineName} 의 PingMen 과 연결되었습니다. Claude Code 가 일을 마치면 이렇게 알려 드립니다.", $"Connected to PingMen on {Environment.MachineName}. This is how you hear from Claude Code when it finishes."),
        How = Say.T("⏱ 3분 12초 · 파일 2개 수정 (Program.cs, README.md) · 명령 4번 실행", "⏱ 3m 12s · 2 files edited (Program.cs, README.md) · 4 commands run"),
        Ask = Say.T("변경 사항을 커밋할까요?", "Commit the changes?"), Options = new() { Say.T("커밋", "Commit"), Say.T("나중에", "Later") },
    };

    /// <summary>'모든 작업이 끝났을 때' 알림 설정을 명령줄에서</summary>
    static int AllDone(string[] a)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var c = Config.Load();
        switch (a.Length == 0 ? "" : a[0].ToLowerInvariant())
        {
            case "": break;
            case "on": c.Rules.AllDoneAlert = true; c.Save(); break;
            case "off": c.Rules.AllDoneAlert = false; c.Save(); break;
            case "text" when a.Length > 1: c.Rules.AllDoneText = a[1] == "--reset" ? Rules.AllDoneStd : string.Join(" ", a.Skip(1)); c.Rules.AllDoneText = c.Rules.AllDoneTitle(); c.Save(); break;
            default: Console.Error.WriteLine(Say.T("alldone [on|off|text <띄울 말>|text --reset]", "alldone [on|off|text <your text>|text --reset]")); return 1;
        }
        Console.WriteLine((c.Rules.AllDoneAlert ? Say.T("켜짐 · ", "on · ") : Say.T("꺼짐 · ", "off · ")) + c.Rules.AllDoneTitle());
        return 0;
    }

    /// <summary>상태: 창이 켜져 있는지 · Claude Code 에 연결됐는지. 폰은 암호화된 알림을 받기만 해서 몇 대인지 알 수 없음 (devices = null)</summary>
    static int Status(bool json)
    {
        var c = Config.Load(); string mode = RunMode.Current(c), marker = mode == RunMode.DeckNow ? RunMode.DeckMarker : Marker; int n = 0;
        try { n = HookSetup.Installed(marker); } catch { }
        bool open; using (var m = new Mutex(false, WindowMutex)) { try { open = !m.WaitOne(0); if (!open) m.ReleaseMutex(); } catch (AbandonedMutexException) { open = false; m.ReleaseMutex(); } }
        var d = NamuLabs.CmdPipe.Ok("version", Version, "running", open, "linked", n == HookSetup.Events.Length, "devices", null, "hooks", n, "hooksAll", HookSetup.Events.Length, "mode", mode, "alerts", c.Rules.Mode, "waiting", Outbox.Count);
        NamuLabs.CmdPipe.Print(json ? NamuLabs.CmdPipe.Json(d) : string.Join("\n", d.Where(x => x.Key != "ok").Select(x => x.Key.PadRight(10) + " " + (x.Value is string s ? s : NamuLabs.CmdPipe.Json(x.Value)))));
        return 0;
    }
    /// <summary>창이 떠 있는 동안 갖고 있는 표시 (여러 창이어도 하나만)</summary>
    static string WindowMutex => @"Local\ClaNotiNow.Window" + (Environment.GetEnvironmentVariable("CLANOTINOW_HOME") is { Length: > 0 } ? ".test" : "");

    static int TestJson()
    {
        var cfg = Config.Load(); var a = TestAlert(); var r = Relay.SendAsync(a, cfg).GetAwaiter().GetResult();
        Log.Write($"{a.Kind,-5} {r.Text} · {a.Title}");
        NamuLabs.CmdPipe.Print(NamuLabs.CmdPipe.Json(r.Ok ? NamuLabs.CmdPipe.Ok("message", Say.T("시험 알림을 보냈습니다.", "The test alert was sent.")) : NamuLabs.CmdPipe.Fail(r.Again ? "offline" : "send-failed", r.Text)));
        return r.Ok ? 0 : 1;
    }

    /// <summary>하루 정리: today [yyyy-MM-dd] [--json]</summary>
    static int Today(string[] a)
    {
        bool json = a.Contains("--json"); string day = a.FirstOrDefault(x => x != "--json"); var at = DateTime.Today; Config.Load();
        if (day != null && !DateTime.TryParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out at))
        { NamuLabs.CmdPipe.Print("today [yyyy-MM-dd] [--json]", true); return 2; }
        var d = NewLedger().Day(at);
        if (json)
        {
            NamuLabs.CmdPipe.Print(NamuLabs.CmdPipe.Json(NamuLabs.CmdPipe.Ok("day", d.D, "turns", d.N, "seconds", d.Sec, "files", d.Files, "commands", d.Cmds,
                "projects", (d.Top ?? new()).Select(x => (object)new Dictionary<string, object> { ["name"] = x.P, ["turns"] = x.N, ["seconds"] = x.Sec }).ToList())));
            return 0;
        }
        NamuLabs.CmdPipe.Print(d.N == 0 ? d.D + "  " + Say.T("마친 작업이 없습니다", "no finished work") : d.D + "  " + DayLine(d) + string.Concat((d.Top ?? new()).Select(x => "\n  " + x.P + "  " + Composer.Duration((int)x.Sec) + Say.T($" · {x.N}번", $" · {x.N}×"))));
        return 0;
    }
    /// <summary>"작업 7번 · 3시간 12분 · 파일 34개 · 명령 56번"</summary>
    public static string DayLine(DayInfo d) => Say.T($"작업 {d.N}번 · {Composer.Duration((int)d.Sec)} · 파일 {d.Files}개 · 명령 {d.Cmds}번", $"{d.N} task{(d.N == 1 ? "" : "s")} · {Composer.Duration((int)d.Sec)} · {d.Files} file{(d.Files == 1 ? "" : "s")} · {d.Cmds} command{(d.Cmds == 1 ? "" : "s")}");

    static int Test() { Config.Load(); return Send(TestAlert()); }
    static int Send(Alert a)
    {
        var cfg = Config.Load();
        var r = Relay.SendAsync(a, cfg).GetAwaiter().GetResult();
        Log.Write($"{a.Kind,-5} {r.Text} · {a.Title}");
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine(r.Text);
        return r.Ok ? 0 : 1;
    }

    static int Decode(string msg)
    {
        var cfg = Config.Load();
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine(Relay.Open(msg.Trim(), cfg.KeyBytes).ToJson());
        return 0;
    }
}
