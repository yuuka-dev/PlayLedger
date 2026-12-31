using System.Globalization;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.DepartureLock;

/// <summary>非常口の窓: 確定した回を外す前に 30 秒待つ．「やめる」（Esc，×）で取りやめ．</summary>
internal sealed class ReleaseWindow : Form
{
    /// <summary>文の幅（96 DPI のときの画素数）．これより長い文は折り返す．</summary>
    private const int TextWidth = 420;

    private readonly TimeProvider _time;
    private readonly Localizer _text;
    private readonly long _openedAt;
    private readonly Label _countdown;
    private readonly Font _font = new("Meiryo UI", 9f);
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 200 };

    /// <summary>窓を作る（まだ出さない）．30 秒は，作ったときから数える．</summary>
    /// <param name="roundText">外す回．</param>
    /// <param name="text">文言．</param>
    /// <param name="time">時計．</param>
    /// <param name="note">説明のあとに足す 1 行．空なら足さない．</param>
    public ReleaseWindow(string roundText, Localizer text, TimeProvider time, string note = "")
    {
        _time = time;
        _text = text;
        _openedAt = time.GetTimestamp();

        Text = text["lock.title"];
        Font = _font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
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
        panel.Controls.Add(NewLabel(string.Format(CultureInfo.InvariantCulture, text["lock.release.confirm"], roundText)));
        if (note.Length > 0)
        {
            panel.Controls.Add(NewLabel(note));
        }

        _countdown = NewLabel(string.Empty);
        panel.Controls.Add(_countdown);
        var cancel = new Button
        {
            AutoSize = true,
            Text = text["lock.release.cancel"],
            DialogResult = DialogResult.Cancel,
            Anchor = AnchorStyles.Right,
        };
        panel.Controls.Add(cancel);
        Controls.Add(panel);
        CancelButton = cancel;

        _clock.Tick += (_, _) => UpdateClock();
        UpdateClock();
    }

    /// <summary>窓を出して待つ．30 秒たてば true，やめたら false．</summary>
    public static bool Confirm(string roundText, Localizer text, string note)
    {
        using var window = new ReleaseWindow(roundText, text, TimeProvider.System, note);
        return window.ShowDialog() == DialogResult.OK;
    }

    /// <summary>窓に出す回（「12/23（水）20:00〜21:00」の形．設定のタイムゾーンで）．</summary>
    internal static string RoundText(ConfirmedRound round, TimeZoneInfo zone, Localizer text)
    {
        var start = TimeZoneInfo.ConvertTime(round.StartUtc, zone);
        var end = TimeZoneInfo.ConvertTime(round.EndUtc, zone);
        return string.Format(
            CultureInfo.InvariantCulture,
            text["lock.release.round"],
            start.Month,
            start.Day,
            text[$"format.weekday.{(int)start.DayOfWeek}"],
            start.ToString("HH:mm", CultureInfo.InvariantCulture),
            end.ToString("HH:mm", CultureInfo.InvariantCulture));
    }

    /// <summary>残りの秒を書き直し，30 秒たっていれば，進むことにして閉じる（窓のタイマーが呼ぶ）．</summary>
    internal void UpdateClock()
    {
        var left = LockDefaults.ReleaseWait - _time.GetElapsedTime(_openedAt);
        if (left <= TimeSpan.Zero)
        {
            _clock.Stop();
            DialogResult = DialogResult.OK;
            return;
        }

        _countdown.Text = string.Format(
            CultureInfo.InvariantCulture, _text["lock.release.countdown"], (int)Math.Ceiling(left.TotalSeconds));
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate(); // 画面から起こしたときに，後ろに隠れないように
        _clock.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clock.Dispose();
        }

        base.Dispose(disposing);
        if (disposing)
        {
            _font.Dispose();
        }
    }

    private Label NewLabel(string text) => new()
    {
        AutoSize = true,
        MaximumSize = new Size(LogicalToDeviceUnits(TextWidth), 0),
        Text = text,
        UseMnemonic = false,
    };
}
