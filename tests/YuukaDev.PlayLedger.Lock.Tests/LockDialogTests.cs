using System.Drawing;
using System.Reflection;
using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.DepartureLock.Tests;

/// <summary>窓のテスト．窓は作るだけで画面に出さず，出す操作と前に出す操作は，数えるだけのものに差し替える．</summary>
public class LockDialogTests
{
    private const int WsExNoActivate = 0x08000000;

    private static readonly DateTimeOffset Now = new(2026, 12, 23, 11, 0, 0, TimeSpan.Zero);
    private static readonly Localizer Japanese = Localizer.Load(Languages.Japanese);
    private static readonly GameKey Foo = new(GameKind.Folder, "Foo");
    private static readonly GameKey Bar = new(GameKind.Folder, "Bar");

    // 既定のボタンを置かない（Enter や Esc で押されないように）
    [Fact]
    public void Dialog_HasNoDefaultButtons() => Sta.Run(() =>
    {
        using var harness = new Harness();
        harness.Dialog.Present(Locked(), Japanese);

        Assert.Null(harness.Dialog.AcceptButton);
        Assert.Null(harness.Dialog.CancelButton);
        Assert.False(harness.Dialog.ShowInTaskbar);
    });

    // 出してから，と，中身が変わってから，1 秒は押せない
    [Fact]
    public void Dialog_ButtonsAreDisabled_ForOneSecond_AfterContentModeChanges() => Sta.Run(() =>
    {
        using var harness = new Harness();
        harness.Dialog.Present(Locked(), Japanese);
        var minute = Assert.Single(Buttons(harness.Dialog));
        Assert.False(minute.Enabled);

        harness.Advance(0.9);
        Assert.False(minute.Enabled);
        harness.Advance(0.1);
        Assert.True(minute.Enabled);

        // 同じ中身の書き直しでは，押せるまま
        harness.Dialog.Present(Locked(), Japanese);
        Assert.True(Assert.Single(Buttons(harness.Dialog)).Enabled);

        // 中身が変わったら，また 1 秒は押せない
        harness.Dialog.Present(Ended(), Japanese);
        var resume = Buttons(harness.Dialog);
        Assert.Equal(2, resume.Count);
        Assert.All(resume, button => Assert.False(button.Enabled));
        harness.Advance(1);
        Assert.All(resume, button => Assert.True(button.Enabled));
    });

    // 利用者の閉じる操作（×，Alt+F4）は受け付けない．Windows の終了・サインアウトは妨げない
    [Fact]
    public void Dialog_UserClose_IsCancelled_ButShutdownIsNot() => Sta.Run(() =>
    {
        using var harness = new Harness();
        harness.Dialog.Present(Locked(), Japanese);

        var byUser = new FormClosingEventArgs(CloseReason.UserClosing, false);
        Raise(harness.Dialog, "OnFormClosing", byUser);
        var byShutdown = new FormClosingEventArgs(CloseReason.WindowsShutDown, false);
        Raise(harness.Dialog, "OnFormClosing", byShutdown);

        Assert.True(byUser.Cancel);
        Assert.False(byShutdown.Cancel);
    });

    // キーでは押せない（ゲームの操作のキーが，ボタンに入らないように）．マウスでは押せる
    [Fact]
    public void Dialog_KeyPress_DoesNotPressTheButton() => Sta.Run(() =>
    {
        using var harness = new Harness();
        harness.Dialog.Present(Locked(), Japanese);
        harness.Advance(1);
        var minute = Assert.Single(Buttons(harness.Dialog));

        foreach (var key in new[] { Keys.Space, Keys.Enter })
        {
            Raise(minute, "OnKeyDown", new KeyEventArgs(key));
            Raise(minute, "OnKeyUp", new KeyEventArgs(key));
        }

        Raise(minute, "OnClick", EventArgs.Empty); // キーで押したときに起きる出来事
        Assert.Equal(0, harness.Minutes);
        Assert.False(Selectable(minute)); // フォーカスの移動でも選べない
        Assert.False(minute.TabStop);

        Click(minute);
        Assert.Equal(1, harness.Minutes);
    });

    // 押せない 1 秒の間は，押しても何もしない
    [Fact]
    public void Dialog_MouseClick_WhileDisabled_DoesNothing() => Sta.Run(() =>
    {
        using var harness = new Harness();
        harness.Dialog.Present(Locked(), Japanese);

        Click(Assert.Single(Buttons(harness.Dialog)));

        Assert.Equal(0, harness.Minutes);
    });

    // 「再開する」は，そのゲームを戻す
    [Fact]
    public void Dialog_ResumeButton_ResumesThatGame() => Sta.Run(() =>
    {
        using var harness = new Harness();
        harness.Dialog.Present(Ended(), Japanese);
        harness.Advance(1);

        Click(Buttons(harness.Dialog)[1]);

        Assert.Equal([Bar], harness.Resumed);
    });

    // ロック中でも，戻せるゲームの行にだけ「再開する」が出て，そのゲームを戻す
    [Fact]
    public void Dialog_LockedMode_ResumeButtonIsOnTheCanResumeRow() => Sta.Run(() =>
    {
        using var harness = new Harness();
        harness.Dialog.Present(
            Locked() with { Games = [new StoppedGame(Foo, "Foo"), new StoppedGame(Bar, "Bar", true)] }, Japanese);
        harness.Advance(1);

        var resume = Assert.Single(Buttons(harness.Dialog), button => button.Text == "再開する");
        Assert.Equal(["・Bar"], Texts(resume.Parent!));
        Assert.Contains("・Foo", Texts(harness.Dialog));
        Assert.Equal(2, Buttons(harness.Dialog).Count); // もう 1 つは「1 分」

        Click(resume);

        Assert.Equal([Bar], harness.Resumed);
    });

    // ロックになったときだけ前に出す．ほかのときは，前に出さずに出す
    [Fact]
    public void Dialog_ActivatesOnlyWhenItBecomesLocked() => Sta.Run(() =>
    {
        using var harness = new Harness();

        harness.Dialog.Present(Locked(), Japanese);
        harness.Dialog.Present(Locked(), Japanese);
        Assert.Equal((1, 1), (harness.Shown, harness.Activated));

        harness.Dialog.Present(Locked() with { Mode = DialogMode.MinuteGrace, MinuteEndsUtc = Now.AddMinutes(1) }, Japanese);
        harness.Dialog.Present(Locked(), Japanese);
        Assert.Equal((1, 2), (harness.Shown, harness.Activated));

        harness.Dialog.Present(Locked() with { Mode = DialogMode.None, Games = [] }, Japanese);
        harness.Dialog.Present(Ended(), Japanese);
        Assert.Equal((2, 2), (harness.Shown, harness.Activated));
        Assert.False(harness.Dialog.TopMost);
    });

    // 残り時間は，窓が自分で書き直す（周期を待たない）
    [Fact]
    public void Dialog_UpdateClock_RewritesTheRemainingTime() => Sta.Run(() =>
    {
        using var harness = new Harness();
        harness.Dialog.Present(Locked(), Japanese);
        Assert.Contains("ロックの残り 1:00:00", Texts(harness.Dialog));

        harness.Advance(10);

        Assert.Contains("ロックの残り 59:50", Texts(harness.Dialog));
    });

    // 知らせの窓は，フォーカスを取らず，12 秒で消える
    [Fact]
    public void NoticeWindow_DoesNotTakeFocus_AndLasts12Seconds() => Sta.Run(() =>
    {
        using var window = new NoticeWindow("出発まで 30 分");

        Assert.True(ShowsWithoutActivation(window));
        Assert.Equal(WsExNoActivate, ExStyle(window) & WsExNoActivate);
        Assert.True(window.TopMost);
        Assert.False(window.ShowInTaskbar);
        Assert.Equal(TimeSpan.FromSeconds(12), NoticeWindow.Lifetime);
    });

    // 主モニターを取れなければ，知らせの窓は出さない
    [Fact]
    public void NoticeBanner_NoPrimaryMonitor_ShowsNothing() => Sta.Run(() =>
    {
        var shown = new List<Form>();
        using var banner = new NoticeBanner(() => null, new WindowDisplay(shown.Add, _ => { }));

        banner.Show("出発まで 30 分");

        Assert.Empty(shown);
    });

    // 次の知らせは，前の知らせの窓を置き換える．窓は，作業領域の上の端の中央
    [Fact]
    public void NoticeBanner_ShowsAtTheTop_AndReplacesThePreviousOne() => Sta.Run(() =>
    {
        var shown = new List<Form>();
        using var banner = new NoticeBanner(() => new Rectangle(0, 0, 1920, 1040), new WindowDisplay(shown.Add, _ => { }));

        banner.Show("出発まで 30 分");
        banner.Show("最終警告");

        Assert.Equal(2, shown.Count);
        Assert.True(shown[0].IsDisposed);
        Assert.False(shown[1].IsDisposed);
        Assert.Equal(0, shown[1].Top);
        Assert.Equal((1920 - shown[1].Width) / 2, shown[1].Left);
    });

    // 同じ文の窓が出ていれば，増やさない．閉じたあとは，また出す
    [Fact]
    public void MessageWindows_SameText_IsNotShownTwice_UntilClosed() => Sta.Run(() =>
    {
        var shown = new List<Form>();
        using var messages = new MessageWindows(new WindowDisplay(shown.Add, _ => { }));

        messages.Show("Foo を終了しました", "出発ロック", "閉じる");
        messages.Show("Foo を終了しました", "出発ロック", "閉じる");
        messages.Show("Bar を終了しました", "出発ロック", "閉じる");
        Assert.Equal(2, shown.Count);

        shown[0].Dispose();
        messages.Show("Foo を終了しました", "出発ロック", "閉じる");

        Assert.Equal(3, shown.Count);
    });

    // 閉じられる窓は，フォーカスを取らず，「閉じる」で閉じる
    [Fact]
    public void MessageWindow_DoesNotTakeFocus_AndClosesByTheButton() => Sta.Run(() =>
    {
        using var window = new MessageWindow("Foo を終了しました", "出発ロック", "閉じる");
        var close = Assert.Single(Buttons(window));

        Assert.True(ShowsWithoutActivation(window));
        Assert.Equal(WsExNoActivate, ExStyle(window) & WsExNoActivate); // クリックしても，フォーカスを移さない
        Assert.False(Selectable(close));
        Assert.True(window.TopMost);
        Assert.Equal("閉じる", close.Text);
        Assert.Contains("Foo を終了しました", Texts(window));

        Raise(close, "OnClick", EventArgs.Empty);

        Assert.True(window.IsDisposed);
    });

    private static LockView Locked() => new(
        DialogMode.Locked, [new StoppedGame(Foo, "Foo")], Now.AddHours(1), 3, true, null, FullscreenWait.None);

    private static LockView Ended() => new(
        DialogMode.Ended, [new StoppedGame(Foo, "Foo", true), new StoppedGame(Bar, "Bar", true)], null, 0, false, null,
        FullscreenWait.None);

    private static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));

    private static List<Button> Buttons(Control root) => Descendants(root).OfType<Button>().ToList();

    private static List<string> Texts(Control root) => Descendants(root).OfType<Label>().Select(label => label.Text).ToList();

    // マウスの左ボタンで押したときの出来事を起こす
    private static void Click(Button button) => Raise(button, "OnMouseClick", new MouseEventArgs(MouseButtons.Left, 1, 1, 1, 0));

    private static void Raise(Control control, string method, object argument) => control.GetType()
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic, [argument.GetType()])!
        .Invoke(control, [argument]);

    private static bool Selectable(Control control) => (bool)typeof(Control)
        .GetMethod("GetStyle", BindingFlags.Instance | BindingFlags.NonPublic)!
        .Invoke(control, [ControlStyles.Selectable])!;

    private static bool ShowsWithoutActivation(Form form) => (bool)typeof(Form)
        .GetProperty("ShowWithoutActivation", BindingFlags.Instance | BindingFlags.NonPublic)!
        .GetValue(form)!;

    private static int ExStyle(Form form) => ((CreateParams)typeof(Form)
        .GetProperty("CreateParams", BindingFlags.Instance | BindingFlags.NonPublic)!
        .GetValue(form)!).ExStyle;

    /// <summary>にせの時計と，押した回数と出した回数を数える窓の出し方で作った，ダイアログ．</summary>
    private sealed class Harness : IDisposable
    {
        private readonly FakeTimeProvider _time = new(Now);

        public Harness() => Dialog = new LockDialog(
            _time, () => Minutes++, Resumed.Add, new WindowDisplay(_ => Shown++, _ => Activated++), _ => { });

        public LockDialog Dialog { get; }

        public int Minutes { get; private set; }

        public List<GameKey> Resumed { get; } = [];

        public int Shown { get; private set; }

        public int Activated { get; private set; }

        /// <summary>時間を進めて，窓のタイマーと同じ書き直しをする．</summary>
        public void Advance(double seconds)
        {
            _time.Advance(TimeSpan.FromSeconds(seconds));
            Dialog.UpdateClock();
        }

        public void Dispose() => Dialog.Dispose();
    }
}
