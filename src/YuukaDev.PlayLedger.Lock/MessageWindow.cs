namespace YuukaDev.PlayLedger.DepartureLock;

/// <summary>
/// 閉じられる小さな窓（終了の知らせ，触らないゲームの知らせ，ほかのアプリの知らせ）．
/// 見えるように最前面に出すが，フォーカスは取らない（押しても取らない）．UI のスレッドで使う．
/// </summary>
internal sealed class MessageWindow : Form
{
    /// <summary>文の幅（96 DPI のときの画素数）．これより長い文は折り返す．</summary>
    private const int TextWidth = 420;

    private const int WsExNoActivate = 0x08000000;

    private readonly Font _font = new("Meiryo UI", 9f);

    /// <summary>窓を作る（まだ出さない）．</summary>
    /// <param name="message">知らせの文．</param>
    /// <param name="title">窓の見出し．</param>
    /// <param name="closeText">閉じるボタンの文．</param>
    public MessageWindow(string message, string title, string closeText)
    {
        Text = title;
        Font = _font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(LogicalToDeviceUnits(12)),
        };
        panel.Controls.Add(new Label
        {
            AutoSize = true,
            MaximumSize = new Size(LogicalToDeviceUnits(TextWidth), 0),
            Text = message,
            UseMnemonic = false,
        });
        var close = new MouseOnlyButton { AutoSize = true, Text = closeText, Anchor = AnchorStyles.Right };
        close.Click += (_, _) => Close();
        panel.Controls.Add(close);
        Controls.Add(panel);
    }

    protected override bool ShowWithoutActivation => true;

    // クリックしてもフォーカスを取らない（AI に遊ばせているゲームの最中に出ても，奪わないように）．
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExNoActivate;
            return parameters;
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _font.Dispose();
        }
    }
}

/// <summary>閉じられる窓の出し方: 同じ文の窓が出ていれば，増やさない．</summary>
/// <param name="display">窓の出し方．</param>
internal sealed class MessageWindows(WindowDisplay display) : IDisposable
{
    /// <summary>出ている窓（文ごと）．</summary>
    private readonly Dictionary<string, MessageWindow> _open = [];

    /// <summary>知らせの窓を出す．同じ文の窓が出ていれば，何もしない．</summary>
    public void Show(string message, string title, string closeText)
    {
        if (_open.ContainsKey(message))
        {
            return;
        }

        var window = new MessageWindow(message, title, closeText);
        _open.Add(message, window);
        window.Disposed += (_, _) => _open.Remove(message);
        try
        {
            display.Show(window);
        }
        catch
        {
            window.Dispose(); // 出せなかった窓は残さない（次の同じ知らせを出せるように）
            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var window in _open.Values.ToList())
        {
            window.Dispose();
        }
    }
}
