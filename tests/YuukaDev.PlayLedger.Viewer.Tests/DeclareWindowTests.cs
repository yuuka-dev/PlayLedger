using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Declare;
using YuukaDev.PlayLedger.Viewer.Themes;
using static YuukaDev.PlayLedger.Viewer.Tests.SettingsTestData;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>宣言の確認の窓（画面）のテスト．窓は作るだけで，出さない（<c>ShowDialog</c> は，閉じるまで戻らない）．</summary>
public sealed class DeclareWindowTests
{
    private static readonly TimeZoneInfo Tokyo = TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time");

    /// <summary>いまを 2026-12-31 09:10（日本時間）にした窓と，色の一覧．</summary>
    private static (DeclareWindow Window, ResourceDictionary Theme) Make(TimeOnly? defaultDeparture)
    {
        var now = new DateTimeOffset(2026, 12, 31, 9, 10, 0, TimeSpan.FromHours(9)).ToUniversalTime();
        var request = new DeclareDialogRequest(defaultDeparture, ["フー", "バー"], departure =>
        {
            var preview = DeclarePreviews.For(LockSettings.Empty(Tokyo.Id), departure, now);
            return preview with { EndUtc = TimeZoneInfo.ConvertTime(preview.EndUtc, Tokyo) };
        });
        var window = new DeclareWindow(new DeclareWindowModel(request, Ja, new DisplayFormat(Ja)));
        var theme = ThemeLoader.Load(ThemeLoader.Dark);
        window.Resources.MergedDictionaries.Add(theme);
        return (window, theme);
    }

    private static T Named<T>(Window window, string name)
        where T : class => Assert.IsType<T>(window.FindName(name));

    // 既定のボタンはなく，「宣言する」はキーボードのフォーカスを受けない（Enter や Space では押せない）．「やめる」は Esc でも効く
    [Fact]
    public void Window_HasNoDefaultButton_ConfirmIsNotFocusable_CancelIsEscape() => Sta.Run(() =>
    {
        using var errors = new BindingErrorWatch();
        var (window, _) = Make(new TimeOnly(17, 30));

        var root = LayoutOf(window);

        var buttons = Descendants<Button>(root).ToArray();
        Assert.Equal(2, buttons.Length);
        Assert.All(buttons, button => Assert.False(button.IsDefault));
        var confirm = Named<Button>(window, "ConfirmButton");
        var cancel = Named<Button>(window, "CancelButton");
        Assert.False(confirm.Focusable);
        Assert.False(confirm.IsCancel);
        Assert.True(confirm.IsEnabled);
        Assert.Equal("宣言する", confirm.Content);
        Assert.True(cancel.IsCancel);
        Assert.Equal("やめる", cancel.Content);
        Assert.Equal("今日は出発する", window.Title);
        Assert.Equal("17:30", Named<TextBox>(window, "TimeBox").Text);

        var texts = Descendants<TextBlock>(root).Select(block => block.Text).ToArray();
        Assert.Contains("出発の時刻", texts);
        Assert.Contains("フー", texts);
        Assert.Contains("バー", texts);
        Assert.Contains("宣言すると，取り消せません．時刻も変えられません．", texts);
        Assert.Contains("いまから 2026-12-31（木） 18:30 まで（これから 9 時間 20 分），次のゲームを始められません．", texts);
        Assert.Empty(errors.Messages);
    });

    // 打つたびに下の文が替わる．読めない間は「宣言する」を押せない．終わりが翌日のときは，注意の色にする
    [Fact]
    public void Window_Typing_UpdatesPreview_DisablesConfirm_AndColorsTomorrow() => Sta.Run(() =>
    {
        using var errors = new BindingErrorWatch();
        var (window, theme) = Make(defaultDeparture: null);
        LayoutOf(window);
        var box = Named<TextBox>(window, "TimeBox");
        var preview = Named<TextBlock>(window, "PreviewText");
        var confirm = Named<Button>(window, "ConfirmButton");
        Assert.False(confirm.IsEnabled);

        box.Text = "abc";
        FlushBindings();
        Assert.False(confirm.IsEnabled);
        Assert.Equal(string.Empty, preview.Text);

        box.Text = "17:30";
        FlushBindings();
        Assert.True(confirm.IsEnabled);
        Assert.Same(theme["InkBrush"], preview.Foreground);

        box.Text = "9:00";
        FlushBindings();
        Assert.StartsWith("いまから，あす ", preview.Text, StringComparison.Ordinal);
        Assert.Same(theme["DangerBrush"], preview.Foreground);
        Assert.Equal(FontWeights.Bold, preview.FontWeight);
        Assert.NotEqual(Colors.Transparent, ((SolidColorBrush)preview.Foreground).Color);
        Assert.Empty(errors.Messages);
    });
}
