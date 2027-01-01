// 설정 창 — ReNow · DeckNow 와 같은 모양: 왼쪽 내비게이션 · 카드 페이지 · 아래 상태 줄
//   홈(상태 · 사용량 · 기록) · 폰 연결(QR) · Claude Code(실행 방식 · 후크) · 알림 규칙 · 테마 · 정보 · 업데이트
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using ClaNotiNow.Core;
using Microsoft.Win32;
using QRCoder;

namespace ClaNotiNow;

public sealed class MainForm : Form
{
    readonly Config _cfg = Config.Load();
    static Pal P => Pal.Cur;
    static string T(string ko, string en) => Say.T(ko, en);
    /// <summary>테마를 바꿔서 창을 다시 열어야 함 (Program.Main 이 새 테마로 다시 연다)</summary>
    public bool RestartRequested { get; private set; }

    readonly Panel _side = new() { Dock = DockStyle.Left, Width = 214 };
    readonly Panel _bottom = new() { Dock = DockStyle.Bottom, Height = 56 };
    readonly Panel _content = new() { Dock = DockStyle.Fill };
    readonly List<(string key, NavItem nav, FlowLayoutPanel page)> _pages = new();
    string _cur;

    // 상태 표시
    string _sideUsage = "", _sideBase = "";
    readonly Label _sideStatus = new() { AutoSize = false, Dock = DockStyle.Bottom, Height = 76, Padding = new Padding(16, 0, 8, 14), TextAlign = ContentAlignment.BottomLeft, Font = Pal.Small };
    readonly Label _bottomText = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Font = Pal.Body };
    readonly FlatButton _test = new(T("테스트 알림 보내기", "Send a test alert"), FlatButton.Kind.Primary, Ui.GSend);
    Label _homeSub, _homeHook, _hookState, _modeLabel, _modeDesc, _deckNote, _usageNote, _fiveL, _weekL;
    Meter _five, _week;
    readonly PictureBox _qr = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    readonly ListBox _log = new() { IntegralHeight = false, Height = 210, BorderStyle = BorderStyle.None, HorizontalScrollbar = true, Margin = new Padding(0, 4, 0, 0) };
    Radio _all, _each;
    readonly TextBox _allDoneText = new() { MaxLength = Rules.AllDoneMax, Width = 420, BorderStyle = BorderStyle.FixedSingle };
    Switch _stop, _live, _est;
    Card _waitCard, _liveCard, _projCard; Label _waitText, _liveText; FlowLayoutPanel _projRows;
    Switch _allDone, _perm, _content2, _usageSw, _themeAuto, _updAuto;
    bool _syncing;
    readonly NumericUpDown _min = new() { Minimum = 0, Maximum = 3600, Width = 80, BorderStyle = BorderStyle.FixedSingle };
    readonly TextBox _server = new() { Width = 320, BorderStyle = BorderStyle.FixedSingle };
    ThemeTile _tileLight, _tileDark;
    FlatButton _updCheck;

    public MainForm()
    {
        NoFlicker.CloakUntilPainted(this);   // 처음 뜰 때 검은 화면 · 반쯤 그린 모습 안 보이게
        Text = "PingMen";
        Font = Pal.Body;
        ClientSize = new Size(1000, 720);
        MinimumSize = new Size(860, 600);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = P.Window; ForeColor = P.Text;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        // 도킹: 나중에 넣은 것이 먼저 자리를 잡는다 → 왼쪽 메뉴가 세로 전체, 아래 줄은 내용 아래만
        Controls.Add(_content); Controls.Add(_bottom); Controls.Add(_side);
        BuildSide(); BuildBottom();

        AddPage("home", Ui.GHome, T("홈", "Home"), BuildHome);
        AddPage("phone", Ui.GPhone, T("폰 연결", "Connect phone"), BuildPhone);
        AddPage("claude", Ui.GCode, "Claude Code", BuildClaude);
        AddPage("rules", Ui.GBell, T("알림 규칙", "Alert rules"), BuildRules);
        AddPage("day", Ui.GDay, T("하루 정리", "Day summary"), BuildDay);
        AddSeparator();
        AddPage("theme", Ui.GTheme, T("테마", "Look"), BuildTheme);
        AddPage("about", Ui.GInfo, T("정보 · 업데이트", "About · Updates"), BuildAbout);
        ShowPage(Program.ReopenPage ?? "home");
        Program.ReopenPage = null;

        DrawQr(); RefreshHook(); RefreshLog(); RefreshLive();
        var timer = new System.Windows.Forms.Timer { Interval = 3000 };
        timer.Tick += (_, _) => { RefreshLog(); RefreshUsage(); RefreshLive(); if (_cur == "day") RefreshDay(false); };
        timer.Start();
        SystemEvents.UserPreferenceChanged += OnSystemTheme;
        FormClosed += (_, _) => SystemEvents.UserPreferenceChanged -= OnSystemTheme;
        NowBoot.Load = () => !_cfg.NoBootAnim; NowBoot.Save = v => { _cfg.NoBootAnim = !v; _cfg.Save(); };
        Shown += (_, _) => NowBoot.Play(this);
        Shown += async (_, _) =>
        {
            if (!_cfg.SetupDone)
            {
                // 1.5.0 전부터 쓰던 사람(실행 방식을 이미 고름)에게는 업데이트 뒤 마법사를 띄우지 않는다
                if (RunMode.Current(_cfg) != null) { _cfg.SetupDone = true; _cfg.Save(); }
                else { await RunSetup(true); if (IsDisposed || !Visible) return; }
            }
            if (Updater.Due() && _updAuto.Checked) await CheckUpdate(false);
        };
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Pal.DarkTitle(Handle, P.Dark); }

    // ───────────────────────── 틀 ─────────────────────────
    readonly FlowLayoutPanel _nav = new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill, Padding = new Padding(12, 16, 12, 0) };

    void BuildSide()
    {
        _side.BackColor = P.Sidebar;
        _side.Paint += (_, e) => { using var pen = new Pen(P.Border); e.Graphics.DrawLine(pen, _side.Width - 1, 0, _side.Width - 1, _side.Height); };
        _nav.BackColor = P.Sidebar;
        _sideStatus.BackColor = P.Sidebar;
        _side.Controls.Add(_nav); _side.Controls.Add(_sideStatus);
    }

    void BuildBottom()
    {
        _bottom.BackColor = P.Surface;
        _bottom.Paint += (_, e) => { using var pen = new Pen(P.Border); e.Graphics.DrawLine(pen, 0, 0, _bottom.Width, 0); };
        _bottomText.ForeColor = P.SubText; _bottomText.BackColor = P.Surface;
        _test.BackColor = P.Surface;
        _bottom.Controls.Add(_bottomText); _bottom.Controls.Add(_test);
        void Place()
        {
            _test.Location = new Point(_bottom.Width - _test.Width - 22, (_bottom.Height - _test.Height) / 2);
            _bottomText.SetBounds(24, 1, Math.Max(50, _test.Left - 34), _bottom.Height - 1);   // 위 테두리 선을 가리지 않게
        }
        _bottom.Resize += (_, _) => Place(); _test.SizeChanged += (_, _) => Place(); Place();
        _test.Click += async (_, _) => await SendTest();
    }

    void AddSeparator() => _nav.Controls.Add(new Panel { Height = 1, Width = 178, BackColor = P.Border, Margin = new Padding(6, 6, 6, 10) });

    void AddPage(string key, string glyph, string title, Action<FlowLayoutPanel> build)
    {
        var nav = new NavItem(glyph, title) { Width = 188 };
        nav.Click += (_, _) => ShowPage(key);
        _nav.Controls.Add(nav);
        var page = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
            Padding = new Padding(28, 22, 28, 12), BackColor = P.Window, Visible = false,
        };
        if (key != "home")
        {
            page.Controls.Add(Ui.Text(title, Pal.Huge, P.Text, new Padding(0, 0, 0, 2)));
            page.Controls.Add(Ui.Sub(PageSub(key), new Padding(2, 0, 0, 14)));
        }
        build(page);
        page.Resize += (_, _) => FitPage(page);
        _content.Controls.Add(page);
        _pages.Add((key, nav, page));
    }

    static string PageSub(string key) => key switch
    {
        "phone" => T("폰 앱과 이 PC 를 QR 로 한 번 연결합니다", "Connect the phone app and this PC once with a QR code"),
        "claude" => T("실행 방식과 Claude Code 후크", "How it runs and the Claude Code hooks"),
        "rules" => T("언제 · 무엇을 알릴지", "When and what to send"),
        "day" => T("이 PC 에서 Claude Code 가 마친 일. 이 기록은 PC 에만 있고, 폰에는 하루 합계만 암호화해 보냅니다", "What Claude Code finished on this PC. The record stays here; the phone only gets the day's totals, encrypted"),
        "theme" => T("Rewynd · TapDeck 과 같은 심플 라이트 · 심플 다크", "Theme, language and the start screen"),
        "about" => T("버전 · 업데이트 · 링크", "Version, updates and links"),
        _ => "",
    };

    static System.Globalization.CultureInfo Ci => System.Globalization.CultureInfo.GetCultureInfo(Say.En ? "en-US" : "ko-KR");

    static void FitPage(FlowLayoutPanel page)
    {
        int w = page.Width - page.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 4;   // 세로 스크롤바 자리를 늘 빼 두어 가로 스크롤바가 생기지 않게
        if (w < 200) return;
        page.SuspendLayout();
        foreach (Control c in page.Controls)
            if (c is Card card) card.FitWidth(w);
            else if (c is Label l) l.MaximumSize = new Size(w, 0);
        page.ResumeLayout();
    }

    // 그리기를 멈춘 채 페이지를 바꾸고 한 번에 그림
    /// <summary>(개발용 캡처) 페이지 맨 아래로</summary>
    public void ScrollEnd() { var p = _pages.First(x => x.key == _cur).page; p.AutoScrollPosition = new Point(0, 99999); p.PerformLayout(); }
    public void ShowPage(string key) => NoFlicker.Freeze(this, () => ShowPageCore(key));
    void ShowPageCore(string key)
    {
        if (!_pages.Any(p => p.key == key)) key = "home";
        _cur = key;
        foreach (var (k, nav, page) in _pages)
        {
            nav.Selected = k == key;
            page.Visible = k == key;
            if (k == key) { if (key == "day") RefreshDay(true); else if (key == "rules") FillProjects(); FitPage(page); page.BringToFront(); }
        }
    }

    static Card Card(FlowLayoutPanel page, string title = null, string sub = null) { var c = new Card(title, sub); page.Controls.Add(c); return c; }

    // ───────────────────────── 페이지 ─────────────────────────
    void BuildHome(FlowLayoutPanel page)
    {
        // 머리 카드: 아이콘 · 이름 · 버전 · 바로가기 버튼 (ReNow 홈과 같은 자리)
        var head = Card(page);
        var top = new Panel { Height = 76, Width = 620, BackColor = P.Surface, Margin = new Padding(0, 0, 0, 8) };
        var icon = new PictureBox { Size = new Size(64, 64), Location = new Point(0, 4), SizeMode = PictureBoxSizeMode.Zoom, BackColor = P.Surface, Image = AppIcon() };
        var name = Ui.Text("PingMen", Pal.Huge, P.Text); name.Location = new Point(80, 2);
        _homeSub = Ui.Sub(""); _homeSub.Location = new Point(82, 46);
        top.Controls.AddRange(new Control[] { icon, name, _homeSub });
        head.Add(top);
        head.Add(new Row(
            Btn(T("테스트 알림", "Test alert"), async (_, _) => await SendTest(), FlatButton.Kind.Primary, Ui.GSend),
            Btn(T("폰 연결", "Connect phone"), (_, _) => ShowPage("phone"), glyph: Ui.GPhone),
            Btn(T("실행 방식 바꾸기", "Change how it runs"), async (_, _) => await ChooseMode(false), glyph: Ui.GSwap),
            Btn(T("업데이트 확인", "Check for updates"), async (_, _) => await CheckUpdate(true), glyph: Ui.GSync)));

        var st = Card(page, T("Claude Code 연결", "Claude Code connection"));
        _homeHook = st.Add(Ui.Text("", Pal.Bold));
        st.Add(Ui.Sub(T("작업이 끝나거나 · 질문 · 권한 확인을 기다리면 폰으로 알립니다. 새로 여는 Claude Code 세션부터 적용됩니다.", "Your phone is alerted when work finishes, or when Claude asks something or waits for permission. Applies to Claude Code sessions you open from now on.")));

        _waitCard = Card(page, T("보내지 못한 알림", "Alerts that could not be sent"));
        _waitText = _waitCard.Add(Ui.Sub(""));
        _waitCard.Add(new Row(Btn(T("지금 다시 보내기", "Send again now"), async (_, _) => { bool ok = await Outbox.Drain(_cfg); RefreshLog(); RefreshLive(); Toast(ok ? T("모두 보냈습니다.", "Everything was sent.") : T("아직 중계 서버에 연결되지 않습니다. 연결되면 저절로 보냅니다.", "The relay server is still out of reach. They are sent as soon as it is back.")); }, glyph: Ui.GSync)));
        _liveCard = Card(page, T("지금 하는 일", "Working now"));
        _liveText = _liveCard.Add(Ui.Text(""));

        var us = Card(page, T("Claude 사용량", "Claude usage"));
        _fiveL = us.Add(Ui.Text(T("5시간", "5-hour")));
        _five = us.Add(new Meter());
        _weekL = us.Add(Ui.Text(T("주간", "Weekly")));
        _week = us.Add(new Meter());
        _usageNote = us.Add(Ui.Sub(""));

        var lg = Card(page, T("최근 기록", "Recent activity"));
        _log.BackColor = P.Surface2; _log.ForeColor = P.Text; _log.Font = Pal.Small;
        lg.Add(_log);
    }

    void BuildPhone(FlowLayoutPanel page)
    {
        var c = Card(page, T("QR 로 연결", "Connect with a QR code"), T("폰에 PingMen 앱을 설치하고 'QR 찍기'로 이 코드를 찍으세요. (또는 '코드 복사' → 폰의 '코드 붙여넣기')", "Install the PingMen app on your phone and use 'Scan QR' on this code. (Or 'Copy code' here, then 'Paste code' on the phone.)"));
        var frame = new Panel { Size = new Size(256, 256), BackColor = Color.White, Margin = new Padding(0, 4, 0, 8), Padding = new Padding(8) };
        _qr.Dock = DockStyle.Fill;
        frame.Controls.Add(_qr);
        c.Add(frame);
        c.Add(new Row(
            Btn(T("코드 복사", "Copy code"), (_, _) => { Clipboard.SetText(_cfg.PairUri); Toast(T("페어링 코드를 복사했습니다. 폰 앱의 '코드 붙여넣기'에 넣으세요.", "The pairing code was copied. Use 'Paste code' in the phone app.")); }, glyph: Ui.GCopy),
            Btn(T("새 키 만들기", "Make a new key"), (_, _) =>
            {
                if (MessageBox.Show(this, T("새 비밀 주소와 암호 키를 만듭니다. 이미 연결한 폰은 다시 QR 을 찍어야 합니다.", "This makes a new secret address and key. Phones already connected have to scan the QR code again."), "PingMen", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                _cfg.NewKeys(); _cfg.Save(); DrawQr();
            }, glyph: Ui.GKey)));
        var s = Card(page, T("보안", "Security"));
        s.Add(Ui.Sub(T("알림은 이 PC 에서 암호화(AES-256-GCM)되어 중계 서버를 거쳐 폰에서만 풀립니다. 서버는 무작위 주소와 암호문만 봅니다. QR 이 다른 사람에게 보였다면 '새 키 만들기'를 누르세요.", "Alerts are encrypted on this PC (AES-256-GCM), pass through the relay server and are opened only on the phone. The server sees a random address and encrypted data. If someone else saw the QR code, press 'Make a new key'.")));
        var a = Card(page, T("폰 앱 받기", "Get the phone app"), T("Android 8.0 이상. 릴리스에서 PingMen-<버전>.apk 를 받아 설치합니다. 폰 앱도 스스로 업데이트를 확인합니다.", "Android 8.0 or later. Download PingMen-<version>.apk from the release and install it. The phone app checks for updates on its own."));
        a.Add(new Row(Btn(T("다운로드 페이지", "Download page"), (_, _) => Open(Updater.ReleasesUrl + "/latest"), glyph: Ui.GDownload)));
    }

    void BuildClaude(FlowLayoutPanel page)
    {
        var m = Card(page, T("실행 방식", "How it runs"));
        _modeLabel = m.Add(Ui.Text("", Pal.Bold));
        _modeDesc = m.Add(Ui.Sub(""));
        m.Add(new Row(Btn(T("실행 방식 바꾸기", "Change how it runs"), async (_, _) => await ChooseMode(false), glyph: Ui.GSwap)));

        var h = Card(page, T("Claude Code 후크", "Claude Code hooks"), T("Claude Code 의 사용자 설정(~/.claude/settings.json)에 후크와 사용량용 statusLine 을 넣습니다. 다른 설정은 그대로 두고, 바꾸기 전에 백업합니다.", "Adds hooks and a statusLine for usage to your Claude Code settings (~/.claude/settings.json). Other settings stay as they are, and a backup is made first."));
        _hookState = h.Add(Ui.Text("", Pal.Bold));
        h.Add(new Row(
            Btn(T("후크 설치", "Install hooks"), async (_, _) => await InstallHook(), FlatButton.Kind.Primary, Ui.GLink),
            Btn(T("후크 제거", "Remove hooks"), (_, _) => RemoveHook(), glyph: Ui.GDelete),
            Btn(T("settings.json 열기", "Show settings.json"), (_, _) => { if (File.Exists(HookSetup.SettingsPath)) Process.Start("explorer.exe", $"/select,\"{HookSetup.SettingsPath}\""); }, glyph: Ui.GFolder)));
    }

    void BuildRules(FlowLayoutPanel page)
    {
        var c = Card(page, T("언제 알릴까요", "When to alert"));
        _deckNote = c.Add(Ui.Text(T("TapDeck 플러그인으로 쓰는 중이라 규칙 · 테스트는 TapDeck 앱 › 설정 › 실험실 › Claude Code 알림에서 고릅니다.", "Running as the TapDeck plugin: rules and tests are in the TapDeck app › Settings › Labs › Claude Code alerts."), Pal.Body, P.Warn));
        _all = c.Add(new Radio(T("모든 세션이 끝났을 때 한 번", "Once, when all sessions are done"), T("진행 중인 세션이 모두 끝나면 세션별 요약을 묶어서 한 번 보냅니다.", "One alert with a summary of each session after the last one finishes.")));
        _each = c.Add(new Radio(T("세션 하나가 끝날 때마다", "Every time a session finishes"), T("세션마다 따로 보냅니다.", "A separate alert for each session.")));
        c.Add(Ui.Sub(T("질문이 있거나 답을 기다리면 다른 세션이 돌고 있어도 바로 알립니다.", "Questions are sent right away, even while other sessions are working."), new Padding(0, 2, 0, 8)));
        c.Add(new Row(Ui.Text(T("이보다 짧은 작업은 알리지 않기 (초)", "Skip work shorter than (seconds)"), m: new Padding(0, 8, 10, 0)), Ui.Input(_min)));
        _perm = c.Add(new Switch(T("권한 확인을 기다릴 때도 알림", "Alert when waiting for permission"), T("명령 실행 허락을 기다릴 때", "When Claude waits for you to allow a command")));
        _usageSw = c.Add(new Switch(T("사용량 경고", "Usage warnings"), T("5시간 · 주간 사용량이 80 · 90 · 99 · 100% 를 넘을 때 (터미널 Claude Code 의 statusline 으로 받음)", "At 80 · 90 · 99 · 100% of the 5-hour and weekly limits (from Claude Code in a terminal)")));
        _stop = c.Add(new Switch(T("중간에 멈췄을 때도 알림", "Alert when work stops midway"), T("사용 한도 · 로그인 · 서버 오류로 끝까지 하지 못했을 때. 후크 두 개를 더 겁니다 (Claude Code 2.1.101 이상)", "Usage limit, sign-in or server errors. Adds two more hooks (Claude Code 2.1.101 or later)")));
        _content2 = c.Add(new Switch(T("요약 · 질문 내용을 알림에 넣기", "Include summaries and questions"), T("끄면 세션 이름과 종류만 보냅니다", "Off sends only the session name and the kind of alert")));

        var d = Card(page, T("모든 작업이 끝났을 때", "When everything is done"), T("진행 중인 세션도, 뒤에서 도는 에이전트도 없으면 아래 글을 알림 제목으로 띄웁니다. 무엇을 했는지는 그 아래에 그대로 나옵니다.", "When no session and no background agent is working, the text below becomes the title of the alert. What was done is shown under it as usual."));
        _allDone = d.Add(new Switch(T("정해 둔 글로 알리기", "Use my own text"), T("끄면 '작업 완료 · 세션 이름'으로 알립니다", "Off uses 'Done · session name'")));
        d.Add(Ui.Input(_allDoneText));
        d.Add(new Row(Btn(T("저장", "Save"), (_, _) => SaveAllDone(true), FlatButton.Kind.Primary), Btn(T("기본 문구로", "Use the default"), (_, _) => { _allDoneText.Text = Rules.AllDoneDefault; SaveAllDone(true); }), _allDoneTest = Btn(T("폰으로 보내 보기", "Try it on the phone"), async (_, _) => await TestAllDone())));

        _projCard = Card(page, T("프로젝트마다", "Per project"), T("작업 폴더마다 다르게 알립니다. '모두'가 아닌 프로젝트는 '모든 세션이 끝났을 때'를 셀 때도 기다리지 않습니다.", "A different rule for each work folder. Projects not set to 'All' are also not waited for when counting 'all sessions are done'."));
        _projRows = _projCard.Add(new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, BackColor = P.Surface });
        FillProjects();

        var lv = Card(page, T("지금 하는 일을 폰에서 보기", "See current work on the phone"), T("어떤 세션이 언제부터 일하는 중인지 폰 앱 첫 화면에 나옵니다. 폰에서 '소식이 끊기면 알림'을 켜면 PC 가 꺼지거나 멈췄을 때도 알 수 있습니다.", "The phone app shows which sessions are working and since when. With 'Alert me when it goes quiet' on the phone, you also notice when the PC was turned off or got stuck."));
        _live = lv.Add(new Switch(T("지금 하는 일 보내기", "Send current work"), T($"일을 시작하고 마칠 때 조용한 소식을 더 보냅니다 (하루 {Outbox.LiveMax}번까지, 세션 이름과 시작 시각만)", $"Sends a silent update when work starts and ends (up to {Outbox.LiveMax} a day; only session name and start time)")));
        lv.Add(Ui.Text(T("🧪 실험실", "🧪 Labs"), Pal.Bold, P.Text, new Padding(0, 8, 0, 0)));
        _est = lv.Add(new Switch(T("끝날 때 짐작해 보기", "Guess when it will be done"), T("같은 프로젝트의 지난 작업 시간으로만 셈합니다. 처음 하는 종류의 일에는 맞지 않습니다", "Based only on how long earlier work in the same project took. It is wrong for a new kind of work")));

        var s = Card(page, T("중계 서버", "Relay server"), T("기본은 공개 ntfy.sh. 직접 운영하는 ntfy 서버로 바꿀 수 있습니다. 바꾸면 폰에서 QR 을 다시 찍어야 합니다.", "The public ntfy.sh by default. You can use your own ntfy server. After a change, scan the QR code on the phone again."));
        s.Add(Ui.Input(_server));

        SyncRulesUi();
        _allDone.CheckedChanged += (_, _) => { _allDoneText.Enabled = _allDone.Checked; SaveRules(); };
        _allDoneText.Leave += (_, _) => SaveAllDone(false);
        _all.CheckedChanged += (_, _) => SaveRules();
        _perm.CheckedChanged += (_, _) => SaveRules();
        _usageSw.CheckedChanged += (_, _) => SaveRules();
        _content2.CheckedChanged += (_, _) => SaveRules();
        _live.CheckedChanged += (_, _) => { _est.Enabled = _live.Checked; SaveRules(); if (!_syncing) Outbox.Start("flush live"); };
        _est.CheckedChanged += (_, _) => SaveRules();
        _stop.CheckedChanged += (_, _) => SetStop();
        _min.ValueChanged += (_, _) => SaveRules();
        _server.Leave += (_, _) =>
        {
            string v = _server.Text.Trim().TrimEnd('/');
            if (!Uri.TryCreate(v, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) { _server.Text = _cfg.Server; return; }
            if (v == _cfg.Server) return;
            _cfg.Server = v; _cfg.Save(); DrawQr();
            Toast(T("서버를 바꿨습니다. 폰에서 QR 을 다시 찍어 주세요.", "The server was changed. Please scan the QR code on the phone again."));
        };
    }

    void BuildTheme(FlowLayoutPanel page)
    {
        var c = Card(page, T("창 테마", "Window theme"), T("누르면 바로 바뀝니다. 폰 앱도 설정 › 화면 테마에서 같은 방식으로 고릅니다.", "Changes right away. The phone app has the same choice in Settings › Theme."));
        _themeAuto = c.Add(new Switch(T("Windows 밝은/어두운 모드 따라가기 (자동)", "Follow the Windows light/dark mode (auto)"), T("지금 Windows: ", "Windows now: ") + (Pal.SystemDark() ? T("어두움", "dark") : T("밝음", "light"))));
        _tileLight = new ThemeTile(T("심플 라이트", "Simple Light"), T("깔끔한 평면 · 라이트", "Clean, flat · light"), Pal.Light);
        _tileDark = new ThemeTile(T("심플 다크", "Simple Dark"), T("깔끔한 평면 · 다크", "Clean, flat · dark"), Pal.DarkPal);
        c.Add(new Row(_tileLight, _tileDark));
        _themeAuto.Checked = _cfg.Theme is not ("dark" or "light");
        _tileLight.Selected = !P.Dark; _tileDark.Selected = P.Dark;
        _themeAuto.CheckedChanged += (_, _) => SetTheme(_themeAuto.Checked ? "system" : P.Dark ? "dark" : "light");
        _tileLight.Click += (_, _) => SetTheme("light");
        _tileDark.Click += (_, _) => SetTheme("dark");

        var la = Card(page, T("언어", "Language"), T("이 창과 폰으로 가는 알림 글의 언어. Claude 가 쓴 요약은 그대로입니다.", "For this window and the alerts sent to the phone. Summaries written by Claude stay as they are."));
        foreach (var (key, name) in new[] { ("system", T("Windows 표시 언어 따라가기", "Follow the Windows display language")), ("ko", "한국어"), ("en", "English") })
        {
            var rb = la.Add(new Radio(name)); rb.Checked = (_cfg.Lang is "ko" or "en" ? _cfg.Lang : "system") == key;
            rb.CheckedChanged += (_, _) =>
            {
                if (!rb.Checked || _cfg.Lang == key) return;
                bool was = Say.En; _cfg.Lang = key; _cfg.Save(); _cfg.ApplyLang();
                if (Say.En != was) { RestartRequested = true; Program.ReopenPage = _cur; BeginInvoke(Close); }
            };
        }

        var b = Card(page, T("시작 화면", "Start screen"), null);
        var boot = b.Add(new Switch(T("부팅 애니메이션", "Startup animation"), T("앱을 켤 때 부팅 애니메이션 보기", "Play the short animation when the app opens")));
        boot.Checked = NowBoot.Wanted;
        boot.CheckedChanged += (_, _) => NowBoot.Wanted = boot.Checked;
    }

    void BuildAbout(FlowLayoutPanel page)
    {
        var v = Card(page, T("업데이트", "Updates"));
        v.Add(Ui.Text(T("지금 버전 ", "Version ") + Program.Version, Pal.Bold));
        v.Add(Ui.Sub(T("새 버전을 PingMen 안에서 바로 받아 설치합니다.", "New versions are downloaded and installed inside PingMen.")));
        _updCheck = Btn(T("업데이트 확인", "Check for updates"), async (_, _) => await CheckUpdate(true), glyph: Ui.GSync);
        v.Add(new Row(_updCheck));
        _updAuto = v.Add(new Switch(T("하루 한 번 자동으로 확인", "Check once a day"), T("창을 열 때 새 버전이 있는지 봅니다", "Looks for a new version when this window opens")));
        var again = v.Add(new Switch(T("업데이트한 뒤 다시 켜기", "Reopen after updating"), T("끄면 새 버전으로 바꾸기만 하고 이 창은 열지 않습니다", "Off installs the new version without opening this window again")));
        again.Checked = _cfg.Relaunch; again.CheckedChanged += (_, _) => { _cfg.Relaunch = again.Checked; _cfg.Save(); };
        _updAuto.Checked = !_cfg.NoAutoUpdate;
        _updAuto.CheckedChanged += (_, _) => { _cfg.NoAutoUpdate = !_updAuto.Checked; _cfg.Save(); };

        var w = Card(page, T("처음 설정", "Setup guide"), T("처음 켤 때 나온 안내를 다시 엽니다: 테마 · 실행 방식 · 알림 규칙 · 폰 연결 · 업데이트 · 실험실 안내.", "Opens the first-run guide again: theme, how it runs, alert rules, phone, updates and labs."));
        w.Add(new Row(Btn(T("처음 설정 다시", "Run setup again"), async (_, _) => await RunSetup(false), glyph: Ui.GSync)));

        var a = Card(page, "PingMen", T("Claude Code 가 일을 마치면 폰으로 알림. MIT 라이선스 · AI(Claude Code)로 만들었습니다. Anthropic 의 공식 앱이 아닙니다.", "Phone alerts when Claude Code finishes. MIT licence · made with AI (Claude Code). Not an official Anthropic app."));
        a.Add(new Row(
            Btn(T("웹사이트", "Website"), (_, _) => Open("https://kgy9948.github.io/PingMen/"), glyph: Ui.GGlobe),
            Btn("GitHub", (_, _) => Open("https://github.com/" + Updater.Repo), glyph: Ui.GLink),
            Btn(T("기록 폴더", "Log folder"), (_, _) => Process.Start("explorer.exe", $"\"{Config.StateDir}\""), glyph: Ui.GFolder)));
        a.Add(new Row(
            Btn(T("버그 리포트", "Report a bug"), (_, _) => NamuLabs.SupportCore.ShowBugReport(this, new NamuLabs.SupportInfo
            {
                App = "PingMen", Version = Updater.Current.ToString(3), ReportDir = Path.Combine(Config.StateDir, "reports"),
                Files = { Log.ForReport() },
                English = Say.En, Dark = Pal.Cur.Dark, Accent = P.Accent
            })),
            Btn(T("이메일", "Email"), (_, _) => NamuLabs.SupportCore.OpenEmail()),
            Btn("X", (_, _) => NamuLabs.SupportCore.OpenX()),
            Btn(T("후원", "Support"), (_, _) => NamuLabs.SupportCore.OpenDonate())));
    }

    // ───────────────────────── 동작 ─────────────────────────
    static FlatButton Btn(string text, EventHandler click, FlatButton.Kind kind = FlatButton.Kind.Normal, string glyph = null)
    {
        var b = new FlatButton(text, kind, glyph);
        if (click != null) b.Click += click;
        return b;
    }

    static Image AppIcon()
    {
        try
        {
            using var s = typeof(MainForm).Assembly.GetManifestResourceStream("icon.png");
            if (s != null) return new Bitmap(s);
        }
        catch { }
        try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath)?.ToBitmap(); } catch { return null; }
    }

    static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

    void OnSystemTheme(object s, UserPreferenceChangedEventArgs e)
    {
        if (_cfg.Theme is "dark" or "light" || Pal.SystemDark() == P.Dark || !IsHandleCreated) return;
        BeginInvoke(() => { RestartRequested = true; Program.ReopenPage = _cur; Close(); });   // Windows 모드가 바뀌면 새 색으로 다시 연다
    }

    void SetTheme(string t)
    {
        _cfg.Theme = t; _cfg.Save();
        if (Pal.For(t).Dark == P.Dark)
        {
            // 색은 그대로 (자동 ↔ 같은 쪽 고정): 표시만 맞춤
            if (_themeAuto.Checked != (t == "system")) _themeAuto.Checked = t == "system";
            return;
        }
        RestartRequested = true;
        Program.ReopenPage = _cur;
        BeginInvoke(Close);
    }

    async Task SendTest()
    {
        if (RunMode.Current(_cfg) == RunMode.DeckNow) { Toast(T("TapDeck 플러그인으로 쓰는 중입니다. TapDeck 앱 › 설정 › 실험실 › Claude Code 알림의 '테스트 알림'을 쓰세요.", "Running as the TapDeck plugin. Use 'Test alert' in the TapDeck app › Settings › Labs › Claude Code alerts.")); return; }
        _test.Enabled = false;
        try { var r = await Relay.SendAsync(Program.TestAlert(), _cfg); Log.Write("test  " + r.Text); Toast(r.Ok ? T("테스트 알림을 보냈습니다.", "The test alert was sent.") : r.Text); }
        catch (Exception ex) { Log.Write("test  " + ex.Message); Toast(T("보내지 못했습니다: ", "Could not send it: ") + ex.Message); }
        finally { _test.Enabled = true; RefreshLog(); }
    }

    /// <summary>설정 값 → 규칙 페이지 (처음 설정 마법사가 바꾼 뒤에도)</summary>
    void SyncRulesUi()
    {
        _syncing = true;
        var r = _cfg.Rules;
        _all.Checked = r.Mode != "each"; _each.Checked = r.Mode == "each";
        _perm.Checked = r.PermissionAlerts; _usageSw.Checked = r.UsageAlerts; _content2.Checked = r.IncludeContent; _min.Value = Math.Clamp(r.MinSeconds, 0, 3600);
        _live.Checked = r.Live; _est.Checked = r.LabEstimate; _est.Enabled = r.Live;
        try { _stop.Checked = r.StopAlerts && (RunMode.Current(_cfg) == null || HookSetup.HasExtra(Program.Marker)); } catch (Exception ex) when (ex is System.Text.Json.JsonException or FormatException or IOException) { _stop.Checked = r.StopAlerts; }
        _allDone.Checked = _allDoneText.Enabled = r.AllDoneAlert; _allDoneText.Text = r.AllDoneTitle();
        _server.Text = _cfg.Server;
        _syncing = false;
    }

    void SaveRules()
    {
        if (_syncing) return;
        _cfg.Rules.UsageAlerts = _usageSw.Checked;
        _cfg.Rules.Mode = _each.Checked ? "each" : "all";
        _cfg.Rules.PermissionAlerts = _perm.Checked;
        _cfg.Rules.IncludeContent = _content2.Checked;
        _cfg.Rules.AllDoneAlert = _allDone.Checked;
        _cfg.Rules.MinSeconds = (int)_min.Value;
        _cfg.Rules.Live = _live.Checked; _cfg.Rules.LabEstimate = _est.Checked;
        _cfg.Save();
    }

    /// <summary>'중간에 멈췄을 때': 후크가 이미 걸려 있으면 둘을 더하거나 뺌 (아직 안 걸었으면 걸 때 함께)</summary>
    void SetStop()
    {
        if (_syncing) return;
        _cfg.Rules.StopAlerts = _stop.Checked; _cfg.Save();
        try
        {
            string cmd = HookSetup.InstalledCommand(Program.Marker); if (cmd == null || RunMode.Current(_cfg) == RunMode.DeckNow) return;
            HookSetup.Install(cmd, Program.Marker, null, extra: _stop.Checked);
            Toast(T("바꿨습니다. 새로 시작하는 Claude Code 세션부터 적용됩니다.", "Changed. Applies to new Claude Code sessions."));
        }
        catch (Exception ex) { Toast(T("바꾸지 못했습니다: ", "Could not change it: ") + ex.Message); }
        RefreshHook();
    }

    /// <summary>프로젝트마다: 최근 한 달 동안 일한 폴더 + 규칙을 정해 둔 폴더</summary>
    void FillProjects()
    {
        var names = (_cfg.Rules.Projects ?? new()).Where(x => x?.Name != null && x.Mode is "ask" or "off").Select(x => x.Name).Concat(Program.NewLedger().Projects()).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
        string key = string.Join("|", names); if (_projRows.Tag as string == key && _projRows.Controls.Count > 0) return;
        _projRows.Tag = key; _projRows.SuspendLayout();
        foreach (var c in _projRows.Controls.Cast<Control>().ToList()) c.Dispose();
        if (names.Count == 0) { var none = Ui.Sub(T("아직 기록이 없습니다. Claude Code 가 일을 한 번 마치면 여기에 나옵니다.", "Nothing here yet. Projects appear after Claude Code finishes some work.")); none.MaximumSize = new Size(520, 0); _projRows.Controls.Add(none); }
        string[] modes = { "all", "ask", "off" }; object[] labels = { T("모두", "All"), T("질문 · 확인만", "Questions only"), T("알리지 않음", "Nothing") };
        foreach (var n in names)
        {
            var name = new Label { Text = n, AutoSize = false, AutoEllipsis = true, Size = new Size(300, 30), TextAlign = ContentAlignment.MiddleLeft, ForeColor = P.Text, BackColor = P.Surface, Margin = new Padding(0, 2, 10, 2), UseMnemonic = false };
            var box = Ui.Input(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190, Margin = new Padding(0, 4, 0, 2), AccessibleName = n });
            box.Items.AddRange(labels); box.SelectedIndex = Array.IndexOf(modes, _cfg.Rules.For(n));
            box.SelectedIndexChanged += (_, _) => { _cfg.Rules.Set(n, modes[box.SelectedIndex]); _cfg.Save(); };
            _projRows.Controls.Add(new Row(name, box) { WrapContents = false, Margin = Padding.Empty });
        }
        _projRows.ResumeLayout();
    }

    /// <summary>홈: 지금 일하는 세션 · 못 보낸 알림</summary>
    void RefreshLive()
    {
        int wait = Outbox.Count; _waitCard.Visible = wait > 0;
        if (wait > 0) _waitText.Text = T($"중계 서버에 닿지 않아 {wait}개를 가지고 있습니다. 연결되면 저절로 보냅니다 (하루까지).", $"{wait} waiting because the relay server is out of reach. They are sent when it is back (kept for a day).");
        List<LiveItem> l; try { l = Program.NewTracker().Live(_cfg.Rules, Program.NewLedger()); } catch (IOException) { return; }
        _liveCard.Visible = l.Count > 0; long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _liveText.Text = string.Join("\n", l.Select(x => "• " + x.S + (x.P != null && x.P != x.S ? "  (" + x.P + ")" : "") + "  ·  " + Since(now - x.At)
            + (x.Est is { } e ? "  ·  " + Guess(e, x.Est2 ?? e) : "")));
    }
    /// <summary>분까지만 ("12분째")</summary>
    static string Since(long ms) { long m = Math.Max(0, ms / 60000); return m < 1 ? T("방금 시작", "just started") : m < 60 ? T($"{m}분째", $"for {m}m") : T($"{m / 60}시간 {m % 60}분째", $"for {m / 60}h {m % 60}m"); }
    static string Guess(int half, int most) => T($"짐작: 보통 {Mins(half)}, 길면 {Mins(most)}", $"guess: usually {Mins(half)}, up to {Mins(most)}");
    static string Mins(int s) { int m = Math.Max(1, (s + 30) / 60); return m < 60 ? T($"{m}분", $"{m}m") : T($"{m / 60}시간 {m % 60}분", $"{m / 60}h {m % 60}m"); }

    // ───────────────────────── 하루 정리 ─────────────────────────
    WeekBars _week7; Label _dayTitle, _dayLine, _dayTop; readonly ListBox _dayList = new() { IntegralHeight = false, Height = 230, BorderStyle = BorderStyle.None, HorizontalScrollbar = true, Margin = new Padding(0, 4, 0, 0) };
    DateTime _dayStamp;
    void BuildDay(FlowLayoutPanel page)
    {
        var w = Card(page, T("최근 7일", "Last 7 days"), T("막대는 일한 시간의 합계. 막대를 누르거나 ← → 로 날을 고릅니다.", "Bars show total working time. Click a bar or press ← → to choose a day."));
        _week7 = w.Add(new WeekBars()); _week7.Picked += () => RefreshDay(true);
        var d = Card(page);
        _dayTitle = d.Add(Ui.Text("", Pal.CardTitle)); _dayLine = d.Add(Ui.Text("", Pal.Bold)); _dayTop = d.Add(Ui.Sub(""));
        _dayList.BackColor = P.Surface2; _dayList.ForeColor = P.Text; _dayList.Font = Pal.Small; _dayList.AccessibleName = T("그날 마친 작업", "Work finished that day"); d.Add(_dayList);
        d.Add(new Row(Btn(T("글로 복사", "Copy as text"), (_, _) => { try { Clipboard.SetText(DayText()); Toast(T("복사했습니다.", "Copied.")); } catch (System.Runtime.InteropServices.ExternalException) { } }, glyph: Ui.GCopy)));
    }
    void RefreshDay(bool force)
    {
        var stamp = File.GetLastWriteTimeUtc(Path.Combine(Config.StateDir, "turns.jsonl")); if (!force && stamp == _dayStamp && _week7.Last == DateTime.Today) return;
        _dayStamp = stamp; var led = Program.NewLedger();
        _week7.Set(Enumerable.Range(0, 7).Select(i => led.Day(DateTime.Today.AddDays(i - 6))).ToArray());
        var at = _week7.Day; var x = led.Day(at);
        _dayTitle.Text = at == DateTime.Today ? T("오늘", "Today") : at.ToString(Say.En ? "dddd, MMMM d" : "M월 d일 dddd", Ci);
        _dayLine.Text = x.N == 0 ? T("마친 작업이 없습니다", "No finished work") : Program.DayLine(x);
        _dayTop.Visible = x.N > 0; _dayTop.Text = string.Join("\n", (x.Top ?? new()).Select(p => "• " + p.P + "  " + Composer.Duration((int)p.Sec) + T($" · {p.N}번", $" · {p.N}×")));
        _dayList.BeginUpdate(); _dayList.Items.Clear();
        foreach (var t in Enumerable.Reverse(led.All).Where(t => t.Day == at).Take(300))
            _dayList.Items.Add(DateTimeOffset.FromUnixTimeSeconds(t.T).LocalDateTime.ToString("HH:mm") + "   " + Composer.Duration(t.D).PadRight(9) + "  " + t.S + (t.P != null && t.P != t.S ? "  (" + t.P + ")" : ""));
        _dayList.EndUpdate(); _dayList.Visible = x.N > 0;
    }
    string DayText() => _dayTitle.Text + " (" + _week7.Day.ToString("yyyy-MM-dd") + ")\r\n" + _dayLine.Text + "\r\n" + _dayTop.Text.Replace("\n", "\r\n") + "\r\n\r\n" + string.Join("\r\n", _dayList.Items.Cast<string>());

    FlatButton _allDoneTest;
    void SaveAllDone(bool tell)
    {
        _cfg.Rules.AllDoneText = _allDoneText.Text; _cfg.Rules.AllDoneText = _allDoneText.Text = _cfg.Rules.AllDoneTitle(); _cfg.Save();
        if (tell) Toast(T("저장했습니다: ", "Saved: ") + _cfg.Rules.AllDoneText);
    }
    async Task TestAllDone()
    {
        SaveAllDone(false); _allDoneTest.Enabled = false;
        try { var r = await Relay.SendAsync(Composer.AllDoneNow(_cfg.Rules, T("보내 보기입니다. 실제로는 여기에 세션별 요약이 나옵니다.", "This is a try-out. The real alert shows a summary of each session here.")), _cfg); Log.Write("test  " + r.Text); Toast(r.Ok ? T("폰으로 보냈습니다", "Sent to the phone") : r.Text); }
        finally { _allDoneTest.Enabled = true; RefreshLog(); }
    }

    void DrawQr()
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(_cfg.PairUri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        _qr.Image?.Dispose();
        _qr.Image = Image.FromStream(new MemoryStream(png));
    }

    void RefreshHook()
    {
        string mode = RunMode.Current(_cfg);
        bool deck = mode == RunMode.DeckNow;
        _modeLabel.Text = T("지금: ", "Now: ") + RunMode.Label(mode);
        _modeDesc.Text = mode switch
        {
            RunMode.Installed => T($"설치 위치 {Path.GetDirectoryName(Program.InstallPath)} · 시작 메뉴 · '설정 › 앱'에서 제거", $"Installed in {Path.GetDirectoryName(Program.InstallPath)} · Start menu · remove it in Settings › Apps"),
            RunMode.Portable => T($"설정 · 기록이 {Config.ExeDir} 에 있습니다. exe 를 옮기면 '후크 설치'를 다시 누르세요.", $"Settings and logs are in {Config.ExeDir}. If you move the exe, press 'Install hooks' again."),
            RunMode.DeckNow => T("이 PC 의 TapDeck 이 알림을 보냅니다 (TapDeck 앱 › 설정 › 실험실 › Claude Code 알림).", "TapDeck on this PC sends the alerts (TapDeck app › Settings › Labs › Claude Code alerts)."),
            _ => T("설치형 · 포터블 · TapDeck 플러그인 중에서 고르세요.", "Choose installed, portable or the TapDeck plugin."),
        };
        _deckNote.Visible = deck;
        foreach (Control c in new Control[] { _all, _each, _allDone, _allDoneText, _allDoneTest, _perm, _stop, _live, _est, _projRows, _usageSw, _content2, _min, _server }) c.Enabled = !deck;

        string marker = deck ? RunMode.DeckMarker : Program.Marker;
        int n = HookSetup.Installed(marker);
        string cmd = HookSetup.InstalledCommand(marker);
        bool stale = !deck && mode != null && cmd != null && !cmd.Contains(RunMode.HookExe(mode).Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
        bool ok = n == HookSetup.Events.Length && !stale;
        string sl = HookSetup.StatusLine(marker) switch { "ours" => T(" + 사용량(statusLine)", " + usage (statusLine)"), "other" => T(" · 다른 statusLine 이 있어 사용량 알림은 꺼짐", " · another statusLine is in use, so usage alerts are off"), _ => T(" · 사용량용 statusLine 없음", " · no statusLine for usage") };
        string text = n == 0 ? T("○ 아직 연결하지 않았습니다. 'Claude Code' 에서 '후크 설치'를 누르세요.", "○ Not connected yet. Press 'Install hooks' on the Claude Code page.")
            : stale ? T("○ 후크가 다른 위치의 PingMen 을 가리킵니다. '후크 설치'를 다시 누르세요.", "○ The hooks point to PingMen in another place. Press 'Install hooks' again.")
            : n < HookSetup.Events.Length ? T($"○ 후크 일부만 있습니다 ({n}/{HookSetup.Events.Length}). '후크 설치'를 다시 누르세요.", $"○ Only some hooks are there ({n}/{HookSetup.Events.Length}). Press 'Install hooks' again.")
            : (deck ? T("● 연결됨 · TapDeck 으로 보냄", "● Connected · sent by TapDeck") : T("● 연결됨 · 작업 끝 · 질문 · 권한 확인", "● Connected · done · questions · permission")) + sl;
        foreach (var l in new[] { _hookState, _homeHook }) { l.Text = text; l.ForeColor = ok ? P.Good : P.Danger; }
        _sideBase = (ok ? T("● 후크 연결됨", "● Hooks connected") : T("○ 후크 연결 필요", "○ Hooks not connected")) + "\n" + RunMode.Label(mode) + " · v" + Program.Version;
        _sideStatus.ForeColor = ok ? P.Good : P.Danger;
        _homeSub.Text = T($"Claude Code 완료 알림 · v{Program.Version} · {RunMode.Label(mode)} · PC {_cfg.PcName}", $"Alerts from Claude Code · v{Program.Version} · {RunMode.Label(mode)} · PC {_cfg.PcName}");
        RefreshUsage();
    }

    void RefreshUsage()
    {
        var u = UsageWatch.Last(Config.StateDir);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // 초기화 시각이 지났으면 그 창은 0% 로 봄 (새 값은 다음 statusline 에서)
        static bool Gone(UsageWindow w, long now) => w != null && w.Reset > 0 && w.Reset <= now;
        static string Fmt(UsageWindow w, long now)
        {
            if (w == null) return "—";
            if (Gone(w, now)) return T("0%  ·  초기화됨", "0%  ·  reset");
            if (w.Reset <= 0) return $"{w.Pct:0}%";
            var at = DateTimeOffset.FromUnixTimeSeconds(w.Reset).ToLocalTime();
            string when = at.Date == DateTime.Today ? at.ToString("HH:mm") : at.ToString("M'/'d (ddd) HH:mm", Ci);
            return T($"{w.Pct:0}%  ·  초기화까지 {Composer.Duration((int)(w.Reset - now))} ({when})", $"{w.Pct:0}%  ·  resets in {Composer.Duration((int)(w.Reset - now))} ({when})");
        }
        _fiveL.Text = T("5시간  ", "5-hour  ") + Fmt(u?.Five, now); _five.Pct = Gone(u?.Five, now) ? 0 : u?.Five?.Pct ?? 0;
        _weekL.Text = T("주간  ", "Weekly  ") + Fmt(u?.Week, now); _week.Pct = Gone(u?.Week, now) ? 0 : u?.Week?.Pct ?? 0;
        _usageNote.Text = u == null ? T("아직 받은 적 없음 — 사용량은 Claude Code 의 statusline 으로만 들어옵니다. 터미널에서 claude 를 실행하면 기록됩니다 (Claude 데스크톱 앱의 Code 탭은 statusline 을 실행하지 않습니다).", "Nothing received yet. Usage only arrives through Claude Code's statusline, so run claude in a terminal once (the Code tab of the Claude desktop app does not run the statusline).")
            : T($"{DateTimeOffset.FromUnixTimeSeconds(u.At).ToLocalTime():M'/'d HH:mm} 기준", $"As of {DateTimeOffset.FromUnixTimeSeconds(u.At).ToLocalTime():M'/'d HH:mm}") + (now - u.At > 3 * 3600 ? T(" (오래됨 — 터미널의 claude 를 쓰면 새로 받음)", " (old: use claude in a terminal to refresh)") : "") + T(" · 80 · 90 · 99 · 100% 에서 폰으로 경고", " · warnings at 80 · 90 · 99 · 100%");
        _sideUsage = u == null ? "" : "\n" + T("5시간", "5-hour") + $" {(Gone(u.Five, now) ? 0 : u.Five?.Pct ?? 0):0}% · " + T("주간", "Weekly") + $" {(Gone(u.Week, now) ? 0 : u.Week?.Pct ?? 0):0}%";
        _sideStatus.Text = _sideBase + _sideUsage;
        bool deck = RunMode.Current(_cfg) == RunMode.DeckNow;
        string hook = HookSetup.Installed(deck ? RunMode.DeckMarker : Program.Marker) == HookSetup.Events.Length ? T("후크 연결됨", "Hooks connected") : T("후크 연결 필요", "Hooks not connected");
        _bottomText.Text = hook + (u != null ? " · " + UsageWatch.Line(u) : "") + $" · {_cfg.PcName}";
    }

    /// <summary>처음 설정 마법사. 바꾼 값은 닫을 때 저장 (중간에 닫아도 '본 것'), 실행 방식은 '시작하기'일 때만 적용, 테마가 바뀌면 창을 새 색으로 다시 연다</summary>
    async Task RunSetup(bool firstRun)
    {
        string mode = RunMode.Current(_cfg);
        string server = _cfg.Server;
        bool wasDark = P.Dark;
        using (var f = new SetupForm(_cfg, mode, firstRun))
        {
            f.ShowDialog(this);
            _cfg.SetupDone = true; _cfg.Save();
            SyncRulesUi();
            _updAuto.Checked = !_cfg.NoAutoUpdate;
            if (_cfg.Server != server) DrawQr();
            if (f.Finished && f.ModeChoice != mode) await ApplyMode(f.ModeChoice);
        }
        if (IsDisposed || !Visible) return;   // 설치형으로 옮겨 새 창을 연 경우
        RefreshHook();
        if (Pal.For(_cfg.Theme).Dark != wasDark) { RestartRequested = true; Program.ReopenPage = _cur; Close(); }
        else if (_themeAuto.Checked != (_cfg.Theme == "system")) _themeAuto.Checked = _cfg.Theme == "system";
    }

    async Task ChooseMode(bool firstRun)
    {
        using var f = new ModeForm(RunMode.Current(_cfg) ?? RunMode.Installed, firstRun);
        if (f.ShowDialog(this) != DialogResult.OK || f.Choice == null) return;
        await ApplyMode(f.Choice);
    }

    async Task ApplyMode(string m)
    {
        try
        {
            string backup;
            if (m == RunMode.DeckNow)
            {
                string st = await RunMode.ProbeDeckNow();
                if (st != "ok")
                {
                    Toast(st == "off"
                        ? T("이 PC 에서 TapDeck 이 켜져 있지 않습니다. TapDeck 을 켜고 다시 고르세요.", "TapDeck is not running on this PC. Start TapDeck and choose again.")
                        : T("이 PC 의 TapDeck 에는 아직 PingMen 플러그인이 없습니다. TapDeck 을 최신 버전으로 업데이트한 뒤 다시 고르세요.", "TapDeck on this PC has no PingMen plugin yet. Update TapDeck and choose again."));
                    return;
                }
                backup = RunMode.ToDeckNow(_cfg);
                Toast(T("TapDeck 플러그인으로 바꿨습니다. TapDeck 앱 › 설정 › 실험실 › 'Claude Code 알림'을 켜 두세요. 새로 시작하는 Claude Code 세션부터 적용됩니다.", "Switched to the TapDeck plugin. Turn on TapDeck app › Settings › Labs › 'Claude Code alerts'. Applies to new Claude Code sessions.") + Backup(backup));
            }
            else if (m == RunMode.Portable)
            {
                backup = RunMode.ToPortable(_cfg);
                Toast(T($"포터블로 바꿨습니다. 설정은 {Config.ExeDir} 에 있습니다. 새로 시작하는 Claude Code 세션부터 적용됩니다.", $"Now portable. Settings are in {Config.ExeDir}. Applies to new Claude Code sessions.") + StatusNote() + Backup(backup));
            }
            else
            {
                bool elsewhere = !string.Equals(Path.GetFullPath(Environment.ProcessPath ?? Application.ExecutablePath), Program.InstallPath, StringComparison.OrdinalIgnoreCase);
                backup = RunMode.ToInstalled(_cfg);
                Toast(T("설치했습니다. 시작 메뉴에 PingMen 이 생겼고, 새로 시작하는 Claude Code 세션부터 알림이 옵니다.", "Installed. PingMen is in the Start menu, and alerts arrive from new Claude Code sessions on.") + StatusNote() + Backup(backup)
                    + (elsewhere ? T("\n\n설치된 PingMen 으로 창을 다시 엽니다. 지금 이 exe 는 지워도 됩니다.", "\n\nThe window reopens from the installed copy. You can delete this exe.") : ""));
                if (elsewhere) { Process.Start(new ProcessStartInfo(Program.InstallPath) { UseShellExecute = false }); Close(); return; }
            }
        }
        catch (Exception ex) { Toast(T("바꾸지 못했습니다: ", "Could not change it: ") + ex.Message); }
        RefreshHook(); RefreshLog();
    }

    static string Backup(string b) => b != null ? T($"\n\n이전 설정 백업: {b}", $"\n\nBackup of the earlier settings: {b}") : "";
    static string StatusNote() => HookSetup.StatusLineInstalled ? "" : T("\n\n이미 다른 statusLine 이 있어서 사용량 알림용 statusLine 은 설치하지 않았습니다.", "\n\nAnother statusLine is already in use, so the one for usage alerts was not installed.");

    /// <summary>'후크 설치': 지금 실행 방식대로 후크를 다시 건다 (방식을 아직 안 골랐으면 고르게 함)</summary>
    async Task InstallHook()
    {
        string m = RunMode.Current(_cfg);
        if (m == null) await ChooseMode(true); else await ApplyMode(m);
    }

    void RemoveHook()
    {
        try
        {
            string backup = HookSetup.Uninstall(RunMode.Current(_cfg) == RunMode.DeckNow ? RunMode.DeckMarker : Program.Marker);
            Log.Write(T("후크 제거", "Remove hooks") + (backup != null ? T(" (백업 ", " (backup ") + Path.GetFileName(backup) + ")" : ""));
            Toast(T("후크를 제거했습니다.", "The hooks were removed."));
        }
        catch (Exception ex) { Toast(T("제거하지 못했습니다: ", "Could not remove it: ") + ex.Message); }
        RefreshHook(); RefreshLog();
    }

    /// <summary>manual = 업데이트 창을 바로 엶 · 아니면 조용히 확인해 새 버전이 있을 때만 엶</summary>
    async Task CheckUpdate(bool manual)
    {
        var info = UpdateInfo();
        if (manual) { NamuLabs.UpdateCore.Show(this, info); return; }
        var r = await NamuLabs.UpdateCore.Latest(info);
        if (r.Error != null || IsDisposed) return;
        Updater.MarkChecked(r.VerText);
        if (r.Ver > Updater.Current) NamuLabs.UpdateCore.Show(this, info, r);
    }

    NamuLabs.UpdateInfo UpdateInfo()
    {
        bool en = Say.En;
        return new()
        {
            App = "PingMen", Version = Updater.Current.ToString(3), English = en, Dark = P.Dark, Accent = P.Accent, Font = Pal.Body,
            Note = en ? "Alerts from Claude Code pause for a few seconds while it installs. Your phone stays paired, and hooks and settings are kept. Update the phone app separately on the phone."
                : "설치하는 몇 초 동안 Claude Code 알림이 멈춥니다. 연결한 폰 · 후크 · 설정은 그대로라 QR 을 다시 찍지 않아도 됩니다. 폰 앱은 폰에서 따로 업데이트하세요.",
            Asset = n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase), Apply = Updater.Launch, Quit = Close, Relaunch = _cfg.Relaunch
        };
    }

    void RefreshLog()
    {
        var lines = Log.Recent(200).ToArray();
        if (_log.Items.Count == lines.Length && (lines.Length == 0 || (string)_log.Items[0] == lines[0])) return;
        _log.BeginUpdate(); _log.Items.Clear(); _log.Items.AddRange(lines); _log.EndUpdate();
        if (_homeHook != null) RefreshHook();
    }

    void Toast(string msg) => MessageBox.Show(this, msg, "PingMen");
}

/// <summary>이레치 막대: 날마다 일한 시간. 누르거나 ← → 로 고름</summary>
public sealed class WeekBars : Control
{
    DayInfo[] _d = Array.Empty<DayInfo>(); DateTime _first = DateTime.Today.AddDays(-6); int _sel = 6;
    public event Action Picked;
    public DateTime Day => _first.AddDays(_sel);
    public DateTime Last => _first.AddDays(6);
    public WeekBars()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Height = 150; TabStop = true; Cursor = Cursors.Hand; Margin = new Padding(0, 2, 0, 4); AccessibleRole = AccessibleRole.Chart;
    }
    public void Set(DayInfo[] d)
    {
        _d = d; _first = DateTime.Today.AddDays(-6);
        AccessibleName = string.Join(", ", d.Select((x, i) => _first.AddDays(i).ToString("M/d") + " " + Composer.Duration((int)x.Sec))); Invalidate();
    }
    void Pick(int i) { i = Math.Clamp(i, 0, 6); if (i == _sel) return; _sel = i; Invalidate(); Picked?.Invoke(); }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (Width > 0) Pick(e.X * 7 / Width); base.OnMouseDown(e); }
    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Left) Pick(_sel - 1); else if (e.KeyCode == Keys.Right) Pick(_sel + 1); base.OnKeyDown(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Pal.Cur; var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(p.Surface);
        var ci = System.Globalization.CultureInfo.GetCultureInfo(Say.En ? "en-US" : "ko-KR"); long max = Math.Max(1, _d.Length == 0 ? 1 : _d.Max(x => x.Sec));
        int line = Pal.Small.Height + 2; float cw = Width / 7f, top = line + 4, h = Math.Max(10, Height - 2 * line - 12);
        for (int i = 0; i < 7; i++)
        {
            long sec = i < _d.Length ? _d[i].Sec : 0; var cell = new Rectangle((int)(i * cw), 0, (int)cw, Height); bool sel = i == _sel;
            float bh = sec == 0 ? 2 : Math.Max(4, h * sec / max), bw = Math.Min(44, cw - 14);
            using (var b = new SolidBrush(sel ? p.Accent : Color.FromArgb(p.Dark ? 110 : 90, p.Accent))) using (var path = Pal.Round(new RectangleF(cell.X + (cw - bw) / 2, top + h - bh, bw, bh), 5)) g.FillPath(b, path);
            string time = sec == 0 ? "" : sec < 3600 ? Composer.Duration((int)(Math.Max(60, sec) / 60 * 60)).Split(' ')[0] : (sec / 3600.0).ToString("0.#") + (Say.En ? "h" : "시간");
            TextRenderer.DrawText(g, time, Pal.Small, new Rectangle(cell.X, (int)(top + h - bh) - line, cell.Width, line), sel ? p.Text : p.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            string name = i == 6 ? Say.T("오늘", "Today") : _first.AddDays(i).ToString(Say.En ? "ddd d" : "d일 ddd", ci);
            TextRenderer.DrawText(g, name, sel ? Pal.Bold : Pal.Small, new Rectangle(cell.X, Height - line - 2, cell.Width, line + 2), sel ? p.Text : p.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            if (sel && Focused) using (var pen = new Pen(p.Accent, 1.5f)) using (var path = Pal.Round(new RectangleF(cell.X + 3, 1, cw - 6, Height - 3), 7)) g.DrawPath(pen, path);
        }
    }
}

/// <summary>테마 미리보기 타일 (DeckNow 테마 페이지와 같은 작은 창 그림)</summary>
public sealed class ThemeTile : Control
{
    readonly Pal _p; readonly string _desc; bool _sel, _hover;
    public bool Selected { get => _sel; set { _sel = value; Invalidate(); } }
    public ThemeTile(string name, string desc, Pal p)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        Text = name; _desc = desc; _p = p; Size = new Size(220, 176); Cursor = Cursors.Hand; Margin = new Padding(0, 6, 16, 4);
    }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; var cur = Pal.Cur;
        g.Clear(cur.Surface);
        var win = new RectangleF(1, 1, Width - 3, 118);
        using (var path = Pal.Round(win, 10))
        {
            using (var b = new SolidBrush(_p.Window)) g.FillPath(b, path);
            g.SetClip(path);
            using (var b = new SolidBrush(_p.Sidebar)) g.FillRectangle(b, win.X, win.Y, 56, win.Height);
            using (var sel = Pal.Round(new RectangleF(8, 22, 40, 10), 3)) using (var b = new SolidBrush(_p.SidebarSel)) g.FillPath(b, sel);
            using (var b = new SolidBrush(Color.FromArgb(70, _p.SidebarText))) for (int i = 0; i < 3; i++) g.FillRectangle(b, 12, 42 + i * 14, 30, 4);
            var card = new RectangleF(68, 18, win.Width - 80, 86);
            using (var cp = Pal.Round(card, 8))
            {
                using (var b = new SolidBrush(_p.Surface)) g.FillPath(b, cp);
                if (!_p.Dark) using (var pen = new Pen(_p.Border)) g.DrawPath(pen, cp);
            }
            using (var b = new SolidBrush(Color.FromArgb(200, _p.Text))) g.FillRectangle(b, card.X + 10, card.Y + 12, 70, 5);
            using (var b = new SolidBrush(Color.FromArgb(110, _p.SubText))) g.FillRectangle(b, card.X + 10, card.Y + 24, 96, 4);
            using (var b = new SolidBrush(_p.Accent))
            using (var b1 = Pal.Round(new RectangleF(card.X + 10, card.Bottom - 26, 52, 14), 5))
            using (var b2 = Pal.Round(new RectangleF(card.X + 68, card.Bottom - 26, 22, 14), 5)) { g.FillPath(b, b1); g.FillPath(b, b2); }
            g.ResetClip();
            using var pen2 = new Pen(_sel ? cur.Accent : _hover ? cur.SubText : cur.Border, _sel ? 2.5f : 1f);
            g.DrawPath(pen2, path);
        }
        TextRenderer.DrawText(g, Text + (_sel ? "  ✓" : ""), Pal.Bold, new Rectangle(2, 126, Width - 4, 22), _sel ? cur.Accent : cur.Text, TextFormatFlags.Left);
        TextRenderer.DrawText(g, _desc, Pal.Small, new Rectangle(2, 150, Width - 4, 20), cur.SubText, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }
}
