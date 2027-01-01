// 실행 방식 고르기: 설치형 · 포터블 · DeckNow 플러그인 (처음 실행할 때, 그리고 '실행 방식 바꾸기')
//   Now 앱 공통 모양: 창 배경 위에 둥근 카드, 초록 라디오, 평면 버튼
using System.Drawing;
using ClaNotiNow.Core;

namespace ClaNotiNow;

public sealed class ModeForm : Form
{
    public string Choice { get; private set; }

    readonly (string mode, Radio rb)[] _opts;

    public ModeForm(string current, bool firstRun)
    {
        var p = Pal.Cur;
        Text = Say.T("PingMen · 실행 방식", "PingMen · How it runs");
        Font = Pal.Body; BackColor = p.Window; ForeColor = p.Text;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = firstRun ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        ShowInTaskbar = firstRun;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(22, 18, 22, 16), BackColor = p.Window };
        Controls.Add(col);
        col.Controls.Add(Ui.Text(firstRun ? Say.T("PingMen 을 어떻게 쓸까요?", "How should PingMen run?") : Say.T("실행 방식", "How it runs"), Pal.Header, p.Text, new Padding(0, 0, 0, 2)));
        col.Controls.Add(Ui.Sub(firstRun ? Say.T("나중에 '실행 방식 바꾸기'로 바꿀 수 있습니다.", "You can change this later with 'Change how it runs'.") : Say.T("폰 연결(페어링 키)은 그대로 옮겨집니다.", "Your phone stays connected (the pairing key moves along)."), new Padding(0, 0, 0, 12)));

        var card = new Card();
        col.Controls.Add(card);
        _opts = new[]
        {
            (RunMode.Installed, card.Add(new Radio(Say.T("설치형 (권장)", "Installed (recommended)"),
                Say.T("이 PC 에 설치합니다. 시작 메뉴 바로가기가 생기고 '설정 › 앱'에서 지울 수 있습니다. 설정은 사용자 폴더(%APPDATA%)에 둡니다.", "Installs on this PC with a Start menu shortcut; remove it in Settings › Apps. Settings live in your user folder (%APPDATA%).")))),
            (RunMode.Portable, card.Add(new Radio(Say.T("포터블", "Portable"),
                Say.T("설치하지 않고 이 exe 가 있는 폴더에서 씁니다. 설정 · 기록도 같은 폴더에 둡니다. exe 를 옮기면 '후크 설치'를 다시 눌러 주세요.", "No install: runs from the folder this exe is in, with settings and logs next to it. If you move the exe, press 'Install hooks' again.")))),
            (RunMode.DeckNow, card.Add(new Radio(Say.T("TapDeck 플러그인", "TapDeck plugin"),
                Say.T("이 PC 의 TapDeck 이 알림을 보냅니다. 알림은 TapDeck 앱에 뜨고, 규칙도 TapDeck 앱 › 설정 › 실험실 › 'Claude Code 알림'에서 고릅니다.", "TapDeck on this PC sends the alerts. They appear in the TapDeck app, and the rules are in its Settings › Labs › Claude Code alerts.")))),
        };
        foreach (var (_, rb) in _opts) rb.Height = 64;
        card.FitWidth(540);
        var sel = _opts.FirstOrDefault(o => o.mode == current).rb ?? _opts[0].rb;
        sel.Checked = true;

        var btns = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, MinimumSize = new Size(540, 0), Margin = new Padding(0, 2, 0, 0), BackColor = p.Window };
        var ok = new FlatButton(firstRun ? Say.T("시작하기", "Get started") : Say.T("적용", "Apply"), FlatButton.Kind.Primary) { DialogResult = DialogResult.OK, BackColor = p.Window, Margin = new Padding(0, 4, 0, 4) };
        ok.Click += (_, _) => Choice = _opts.First(o => o.rb.Checked).mode;
        btns.Controls.Add(ok);
        if (!firstRun) btns.Controls.Add(new FlatButton(Say.T("취소", "Cancel")) { DialogResult = DialogResult.Cancel, BackColor = p.Window });
        col.Controls.Add(btns);
        AcceptButton = ok;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Pal.DarkTitle(Handle, Pal.Cur.Dark); }
}
