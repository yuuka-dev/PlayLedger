namespace YuukaDev.PlayLedger.DepartureLock;

/// <summary>出発の前の知らせの窓．最前面に出し，フォーカスを取らず，12 秒で消える．UI のスレッドで使う．</summary>
internal sealed class NoticeWindow : Form
{
    /// <summary>出してから消えるまでの時間．</summary>
    internal static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(12);

    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private readonly Font _font = new("Meiryo UI", 12f, FontStyle.Bold);
    private readonly System.Windows.Forms.Timer _lifetime = new() { Interval = (int)Lifetime.TotalMilliseconds };

    /// <summary>窓を作る（まだ出さない）．場所は，出す側が決める．</summary>
    public NoticeWindow(string message)
    {
        Font = _font;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        ControlBox = false; // 見出しのない，細い枠だけの窓
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(LogicalToDeviceUnits(640), LogicalToDeviceUnits(72));
        Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = message,
            TextAlign = ContentAlignment.MiddleCenter,
            UseMnemonic = false,
        });
        _lifetime.Tick += (_, _) => Close();
    }

    protected override bool ShowWithoutActivation => true;

    // クリックしてもフォーカスを取らず，Alt+Tab にも出さない．
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExNoActivate | WsExToolWindow;
            return parameters;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _lifetime.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _lifetime.Dispose();
        }

        base.Dispose(disposing);
        if (disposing)
        {
            _font.Dispose();
        }
    }
}

/// <summary>出発の前の知らせの窓の出し方: 主モニターの上の端に 1 つだけ．主モニターを取れないときは出さない．</summary>
/// <param name="primaryWorkingArea">主モニターの作業領域を返す関数．取れなければ null．</param>
/// <param name="display">窓の出し方．</param>
internal sealed class NoticeBanner(Func<Rectangle?> primaryWorkingArea, WindowDisplay display) : IDisposable
{
    private NoticeWindow? _window;

    /// <summary>主モニターの作業領域．取れない（画面のロック，リモートの切断）ときは null．</summary>
    public static Rectangle? PrimaryWorkingArea()
    {
        try
        {
            return Screen.PrimaryScreen?.WorkingArea;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>知らせを出す．前の知らせの窓は，置き換える．</summary>
    public void Show(string message)
    {
        var window = new NoticeWindow(message);
        if (NoticePlacement.For(primaryWorkingArea(), window.Size) is not { } bounds)
        {
            window.Dispose();
            return;
        }

        _window?.Dispose();
        _window = window;
        window.Bounds = bounds;
        display.Show(window);
    }

    /// <inheritdoc />
    public void Dispose() => _window?.Dispose();
}
