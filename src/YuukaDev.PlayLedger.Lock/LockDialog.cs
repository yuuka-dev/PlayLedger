using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.DepartureLock;

/// <summary>窓を画面に出す操作と，前に出す操作（テストでは，画面に出さないものに差し替える）．</summary>
/// <param name="Show">窓を出す．</param>
/// <param name="Activate">窓を前に出す．</param>
internal sealed record WindowDisplay(Action<Form> Show, Action<Form> Activate)
{
    /// <summary>画面に出す本物．</summary>
    public static WindowDisplay Real { get; } = new(form => form.Show(), form => form.Activate());
}

/// <summary>
/// 止めたゲームのダイアログ．最前面の小さな窓で，タスクバーに出さず，既定のボタンを置かない．
/// ボタンはマウスで押したときだけ効き，出してから，と，中身が変わってから 1 秒は押せない（押しまちがいを防ぐ）．
/// 利用者は閉じられない．残り時間は，窓のタイマーで 1 秒ごとに書き直す．UI のスレッドで使う．
/// </summary>
internal sealed class LockDialog : Form
{
    /// <summary>出してから，と，中身が変わってから，ボタンを押せない時間．</summary>
    private static readonly TimeSpan InputDelay = TimeSpan.FromSeconds(1);

    /// <summary>文の幅（96 DPI のときの画素数）．これより長い文は折り返す．</summary>
    private const int TextWidth = 420;

    private readonly TimeProvider _time;
    private readonly Action _minute;
    private readonly Action<GameKey> _resume;
    private readonly WindowDisplay _display;
    private readonly Action<string> _log;

    private readonly Font _font = new("Meiryo UI", 9f);
    private readonly Font _headingFont = new("Meiryo UI", 11f, FontStyle.Bold);
    private readonly FlowLayoutPanel _panel = NewColumn(FlowDirection.TopDown);
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 1000 };

    // 押せるようになったところで 1 回だけ書き直す（タイマーが少し早く来ても足りるように，少し長くする）．
    private readonly System.Windows.Forms.Timer _unlock = new() { Interval = (int)InputDelay.TotalMilliseconds + 50 };

    /// <summary>部品ごとの，中身の書き方．部品を作り直すたびに入れ替わる．</summary>
    private readonly List<Action<DialogContent>> _fillers = [];

    private readonly List<Button> _buttons = [];
    private LockView? _view;
    private Localizer? _text;

    /// <summary>いまの部品の並びを表す文字列．変わったら作り直して，また 1 秒は押せなくする．</summary>
    private string? _layout;

    private long _changedAt;
    private bool _shown;

    /// <summary>ダイアログを作る（まだ出さない）．</summary>
    /// <param name="time">時計．</param>
    /// <param name="minute">「1 分」が押されたときに呼ぶ．</param>
    /// <param name="resume">「再開する」が押されたときに呼ぶ．</param>
    /// <param name="display">窓の出し方．</param>
    /// <param name="log">ログに 1 行書く関数．</param>
    public LockDialog(TimeProvider time, Action minute, Action<GameKey> resume, WindowDisplay display, Action<string> log)
    {
        _time = time;
        _minute = minute;
        _resume = resume;
        _display = display;
        _log = log;

        Font = _font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ControlBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _panel.Padding = new Padding(LogicalToDeviceUnits(12));
        Controls.Add(_panel);

        _clock.Tick += (_, _) => Safely(UpdateClock);
        _unlock.Tick += (_, _) =>
        {
            _unlock.Stop();
            Safely(UpdateClock);
        };
    }

    // 出すだけではフォーカスを取らない（前に出すのは，ロックになったときだけ）．
    protected override bool ShowWithoutActivation => true;

    private bool Unlocked => _time.GetElapsedTime(_changedAt) >= InputDelay;

    /// <summary>いまの様子を出す．出すものがなければ隠す．ロックになったときは，前に出す．</summary>
    /// <param name="view">いまの様子．</param>
    /// <param name="text">文言．</param>
    public void Present(LockView view, Localizer text)
    {
        var becameLocked = view.Mode == DialogMode.Locked && _view?.Mode != DialogMode.Locked;
        _view = view;
        _text = text;

        var content = LockDialogModel.For(view, _time.GetUtcNow(), text);
        if (!content.Visible)
        {
            _shown = false;
            _clock.Stop();
            _unlock.Stop();
            Hide();
            return;
        }

        Text = text["lock.title"];
        TopMost = content.TopMost;
        var layout = LayoutOf(content);
        if (!_shown || layout != _layout)
        {
            Rebuild(content);
            _layout = layout;
            _changedAt = _time.GetTimestamp();
            _unlock.Stop();
            _unlock.Start();
        }

        UpdateClock();
        if (!_shown)
        {
            _display.Show(this);
            _shown = true;
            _clock.Start();
        }

        if (becameLocked)
        {
            _display.Activate(this);
        }
    }

    /// <summary>残り時間を書き直し，押せる時刻になっていれば，ボタンを押せるようにする（窓のタイマーが呼ぶ）．</summary>
    internal void UpdateClock()
    {
        if (_view is not { } view || _text is not { } text)
        {
            return;
        }

        var content = LockDialogModel.For(view, _time.GetUtcNow(), text);
        if (content.Visible)
        {
            foreach (var fill in _fillers)
            {
                fill(content);
            }
        }

        foreach (var button in _buttons)
        {
            button.Enabled = Unlocked;
        }
    }

    // 利用者の閉じる操作（×，Alt+F4）は受け付けない．Windows の終了・サインアウトは妨げない．
    // プログラムの Close も利用者の操作として届くので，隠すときは Hide を使う．
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clock.Dispose();
            _unlock.Dispose();
        }

        base.Dispose(disposing);
        if (disposing)
        {
            _font.Dispose();
            _headingFont.Dispose();
        }
    }

    // 部品の並びが変わる中身（ボタンの有無や，ゲームの顔ぶれ）を，1 つの文字列にする．残り時間の数字などは含めない．
    private static string LayoutOf(DialogContent content)
    {
        string[] parts =
        [
            content.Heading,
            content.RemainingText is null ? "-" : "remaining",
            content.MinuteButtonText is null ? "-" : "minute",
            content.MinuteNote is null ? "-" : "note",
            .. content.GameNames,
            .. content.GameGroups.Select(Id),
            .. content.ResumeButtons.Select(button => Id(button.Group)),
        ];
        return string.Join('\n', parts);

        static string Id(GameKey group) => $"{group.Kind}:{group.Value}";
    }

    private static FlowLayoutPanel NewColumn(FlowDirection direction) => new()
    {
        FlowDirection = direction,
        WrapContents = false,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
    };

    private void Rebuild(DialogContent content)
    {
        _panel.SuspendLayout();
        while (_panel.Controls.Count > 0)
        {
            _panel.Controls[0].Dispose(); // 破棄すると，親の一覧からも消える
        }

        _fillers.Clear();
        _buttons.Clear();

        var heading = NewLabel(shown => shown.Heading);
        heading.Font = _headingFont;
        _panel.Controls.Add(heading);

        // ゲームごとに 1 行．戻せるゲームは，名前と「再開する」を並べる．
        var buttons = 0; // 「再開する」は，ゲームと同じ順で並んでいる
        for (var i = 0; i < content.GameNames.Count; i++)
        {
            var index = i;
            var group = content.GameGroups[i];
            var name = NewLabel(shown => "・" + shown.GameNames[index]);
            if (buttons == content.ResumeButtons.Count || content.ResumeButtons[buttons].Group != group)
            {
                _panel.Controls.Add(name);
                continue;
            }

            var button = buttons++;
            var row = NewColumn(FlowDirection.LeftToRight);
            name.Anchor = AnchorStyles.Left;
            row.Controls.Add(name);
            row.Controls.Add(NewButton(shown => shown.ResumeButtons[button].Text, () => _resume(group)));
            _panel.Controls.Add(row);
        }

        if (content.RemainingText is not null)
        {
            _panel.Controls.Add(NewLabel(shown => shown.RemainingText));
        }

        if (content.MinuteButtonText is not null)
        {
            _panel.Controls.Add(NewButton(shown => shown.MinuteButtonText, _minute));
        }

        if (content.MinuteNote is not null)
        {
            _panel.Controls.Add(NewLabel(shown => shown.MinuteNote));
        }

        for (var i = 0; i < content.Notes.Count; i++)
        {
            var index = i;
            _panel.Controls.Add(NewLabel(shown => shown.Notes[index]));
        }

        _panel.ResumeLayout(true);
    }

    private Label NewLabel(Func<DialogContent, string?> text)
    {
        // UseMnemonic を切らないと，名前の & が，次の文字の下線として読まれる．
        var label = new Label { AutoSize = true, MaximumSize = new Size(LogicalToDeviceUnits(TextWidth), 0), UseMnemonic = false };
        _fillers.Add(content => label.Text = text(content) ?? string.Empty);
        return label;
    }

    private Button NewButton(Func<DialogContent, string?> text, Action press)
    {
        var button = new MouseOnlyButton { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Enabled = false };

        // Click ではなく MouseClick を使う（キーでの押下や，コードからの押下では起きない）．
        button.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && Unlocked)
            {
                Safely(press);
            }
        };
        _fillers.Add(content => button.Text = text(content) ?? string.Empty);
        _buttons.Add(button);
        return button;
    }

    // 窓の例外は握って，ログに残す（ダイアログの失敗で，止める役を落とさない）．
    private void Safely(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            _log($"error dialog: {e}");
        }
    }
}

/// <summary>キーでは押せず，フォーカスの移動でも選べず，押してもフォーカスを移さないボタン．</summary>
internal sealed class MouseOnlyButton : Button
{
    public MouseOnlyButton()
    {
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
    }
}
