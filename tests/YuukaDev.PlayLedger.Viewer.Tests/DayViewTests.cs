using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Viewer.Day;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class DayViewTests
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);

    /// <summary>場所を比べるときの，小数の誤差の許し幅（画面の座標）．</summary>
    private const double Tolerance = 0.01;

    /// <summary>とても長いゲームの名前（名前の列に収まらない）．</summary>
    private static readonly string VeryLongName = string.Concat(Enumerable.Repeat("とても長いゲームの名前", 12));

    /// <summary>
    /// 画面の結び付けの失敗（名前の打ち間違いなど）を覚える．
    /// WPF は，結び付けに失敗しても例外にせず，診断の出力に書くだけなので，ここで拾う．
    /// </summary>
    private sealed class BindingErrorListener : TraceListener
    {
        private readonly List<string> _messages = [];

        /// <summary>これまでに出た，結び付けの失敗の知らせ．</summary>
        public string[] Messages
        {
            get
            {
                lock (_messages)
                {
                    return [.. _messages];
                }
            }
        }

        /// <inheritdoc />
        public override void Write(string? message)
        {
            lock (_messages)
            {
                _messages.Add(message ?? string.Empty);
            }
        }

        /// <inheritdoc />
        public override void WriteLine(string? message) => Write(message);
    }

    /// <summary>2026-12-22 の UTC の時刻．</summary>
    private static DateTimeOffset At(string time) =>
        new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero) + TimeSpan.Parse(time, CultureInfo.InvariantCulture);

    private static Session Closed(long id, long gameId, DateTimeOffset start, DateTimeOffset end) =>
        new(id, gameId, start, end, end, SessionOrigin.Recorded);

    private static Session Open(long id, long gameId, DateTimeOffset start, DateTimeOffset lastSeen) =>
        new(id, gameId, start, null, lastSeen, SessionOrigin.Recorded);

    private static Game Steam(long id, string name) =>
        new(id, new GameKey(GameKind.Steam, id.ToString(CultureInfo.InvariantCulture)), name, null, false, null, null);

    private static Game Emulator(long id, string name, string platform) =>
        new(id, new GameKey(GameKind.Emulator, $"{platform}|{name}"), name, platform, false, null, null);

    private static Game Folder(long id, string name) =>
        new(id, new GameKey(GameKind.Folder, name), name, null, false, null, null);

    /// <summary>2026-12-22 の集計（いまは 23:00:00，確認が 90 秒より古ければ途切れ）を，読めた結果にする．</summary>
    private static DayLoadResult Loaded(IReadOnlyList<Game> games, params Session[] sessions) =>
        new DayLoadResult.Loaded(DayReportBuilder.Build(
            DayRange.For(Dec22, TimeZoneInfo.Utc), sessions, games, At("23:00:00"), TimeSpan.FromSeconds(90)));

    /// <summary>設計書の見本と同じ 2 本（A が 2:40，B が 1:29）．</summary>
    private static DayLoadResult TwoGames() => Loaded(
        [Steam(1, "A"), Steam(2, "B")],
        Closed(1, 1, At("19:02:11"), At("21:42:30")),
        Closed(2, 2, At("12:05:40"), At("13:35:02")));

    /// <summary>A は記録中（10 秒前に確認），B は確認が途切れている．</summary>
    private static DayLoadResult OpenSessions() => Loaded(
        [Steam(1, "A"), Steam(2, "B")],
        Open(1, 1, At("22:00:00"), At("22:59:50")),
        Open(2, 2, At("20:00:00"), At("20:28:29")));

    /// <summary>
    /// 20 本のゲーム．3 番は，とても長い名前で，札（Steam）と「起動中」の札もつく．
    /// 2 番はエミュレータ（PS3），4 番はフォルダ置き（札なし），5 番は確認が途切れている，6 番は前の日から続いている．
    /// </summary>
    private static DayLoadResult TwentyGamesWithOneVeryLongName()
    {
        var games = new List<Game>();
        var sessions = new List<Session>();
        for (var id = 1L; id <= 20; id++)
        {
            games.Add(id switch
            {
                2 => Emulator(id, "Emu 02", "PS3"),
                3 => Steam(id, VeryLongName),
                4 => Folder(id, "Folder 04"),
                _ => Steam(id, $"Game {id:00}"),
            });

            // 番号の分だけ遊んだことにする（番号が大きいほど長い）．
            var start = At("00:30:00").AddMinutes(20 * id);
            sessions.Add(id switch
            {
                3 => Open(id, id, At("22:00:00"), At("22:59:50")),
                5 => Open(id, id, At("20:00:00"), At("20:28:29")),
                6 => Closed(id, id, new DateTimeOffset(2026, 12, 21, 23, 50, 10, TimeSpan.Zero), At("00:30:00")),
                _ => Closed(id, id, start, start.AddMinutes(id)),
            });
        }

        return Loaded(games, [.. sessions]);
    }

    /// <summary>
    /// 結果を返す読み元と画面の裏側を作って読み，画面を作って並べる（ウィンドウは作らない）．
    /// 結び付けの失敗があれば，ここで失敗にする．
    /// </summary>
    private static (DayView View, DayViewModel ViewModel, ResourceDictionary Theme) BuildAll(DayLoadResult result)
    {
        var source = new FakeDayReportSource { OnLoad = (_, _) => result };
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 22, 23, 0, 0, TimeSpan.Zero));
        var text = Localizer.Load(Languages.Japanese);
        var viewModel = new DayViewModel(source, new DisplayFormat(text), text, clock, TimeZoneInfo.Utc);

        // 読み終えてから画面を作る（このスレッドには同期の文脈がないので，値の書き換えは別のスレッドで済み，画面はまだ見ていない）．
        viewModel.RefreshAsync().GetAwaiter().GetResult();

        // 診断の設定はプロセス全体のものなので，変える前の値を覚えておき，終わったら元に戻す．
        var errors = new BindingErrorListener();
        PresentationTraceSources.Refresh();
        var originalLevel = PresentationTraceSources.DataBindingSource.Switch.Level;
        PresentationTraceSources.DataBindingSource.Listeners.Add(errors);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        try
        {
            var view = new DayView { DataContext = viewModel };
            var theme = ThemeLoader.Load(ThemeLoader.Dark);
            view.Resources.MergedDictionaries.Add(theme);
            view.Measure(new Size(960, 700));
            view.Arrange(new Rect(0, 0, 960, 700));
            view.UpdateLayout();

            Assert.Empty(errors.Messages);
            return (view, viewModel, theme);
        }
        finally
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(errors);
            PresentationTraceSources.DataBindingSource.Switch.Level = originalLevel;
        }
    }

    private static DayView Build(DayLoadResult result) => BuildAll(result).View;

    /// <summary>見た目の木をたどって，指定した型の部品をすべて返す（木の順）．</summary>
    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in Descendants<T>(child))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>その部品と，見た目の木の上のすべての親が，Collapsed や Hidden になっていない（ウィンドウがなくても調べられる）．</summary>
    private static bool IsShown(UIElement element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement { Visibility: not Visibility.Visible })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>出ている文字（隠れていないもの）．</summary>
    private static TextBlock[] ShownTextBlocks(DependencyObject root) => [.. Descendants<TextBlock>(root).Where(IsShown)];

    // 結び付けの失敗を拾う仕掛けは，プロセス全体の診断の設定（結び付けの記録の細かさ）を変える．組み立てたあとは，元の値に戻っている
    [Fact]
    public void Build_AfterReturning_RestoresTheBindingTraceLevel() => Sta.Run(() =>
    {
        PresentationTraceSources.Refresh();
        var before = PresentationTraceSources.DataBindingSource.Switch.Level;

        Build(TwoGames());

        Assert.Equal(before, PresentationTraceSources.DataBindingSource.Switch.Level);
    });

    // 実際に組み立てて並べる．XAML の誤り（存在しない名前，型の違い）は，ここで例外になる
    [Fact]
    public void Layout_WithRows_CreatesOneTrackPerGameAndDoesNotThrow() => Sta.Run(() =>
    {
        var view = Build(TwentyGamesWithOneVeryLongName());
        Assert.Equal(20, Descendants<TimelineTrack>(view).Count());
    });

    [Fact]
    public void Layout_WithNoDatabase_ShowsTheMessageAndNoTracks() => Sta.Run(() =>
    {
        var view = Build(new DayLoadResult.NoDatabase());
        Assert.Empty(Descendants<TimelineTrack>(view));
        Assert.Contains(Descendants<TextBlock>(view), t => t.Text == "まだ記録がありません．記録係を動かすと，ここに出ます．");
    });

    // 画面の裏側の値（日付，合計，数字，行，セッション）と，固定の文言（ラベル，見出し，目盛り）が，文字として出る
    [Fact]
    public void Layout_WithRows_ShowsTheNumbersTheRowsAndTheLabels() => Sta.Run(() =>
    {
        var (view, viewModel, _) = BuildAll(TwoGames());
        var texts = ShownTextBlocks(view).Select(t => t.Text).ToArray();

        string[] expected =
        [
            viewModel.DateText, viewModel.TotalText, viewModel.GamesPlayedText, viewModel.LaunchesText,
            "2026-12-22（火）", "4 時間 9 分", "2", "2 回",
            "遊んだゲーム", "起動",
            "ゲーム", "時間", "割合", "0", "6", "12", "18", "24",
            "A", "Steam", "2:40", "64%", "B", "1:29", "36%",
            "セッション", "開始", "終了", "この日の分",
            "12:05:40", "13:35:02", "1:29:22", "19:02:11", "21:42:30", "2:40:19",
        ];
        foreach (var text in expected)
        {
            Assert.Contains(text, texts);
        }
    });

    // 3 つのボタンは，前の日・次の日・今日のコマンドにつながり，文言を持つ．今日を見ているので，次の日は押せない
    [Fact]
    public void Layout_WithRows_BindsTheButtonsToTheCommands() => Sta.Run(() =>
    {
        var (view, viewModel, _) = BuildAll(TwoGames());
        var buttons = Descendants<Button>(view).ToArray();

        Assert.Equal(3, buttons.Length);
        Assert.Same(viewModel.PreviousCommand, buttons[0].Command);
        Assert.Same(viewModel.NextCommand, buttons[1].Command);
        Assert.Same(viewModel.TodayCommand, buttons[2].Command);
        Assert.Equal(["◀", "▶", "今日"], buttons.Select(b => b.Content));
        Assert.Equal(["前の日", "次の日", null], buttons.Select(b => b.ToolTip));
        Assert.Equal([true, false, true], buttons.Select(b => b.IsEnabled));
    });

    // 各行の帯の部品に，その行の色の番号と帯が渡る
    [Fact]
    public void Layout_WithRows_GivesEachTrackTheSeriesIndexAndTheSegmentsOfItsRow() => Sta.Run(() =>
    {
        var (view, viewModel, _) = BuildAll(TwoGames());
        var tracks = Descendants<TimelineTrack>(view).ToArray();

        Assert.Equal(2, tracks.Length);
        for (var i = 0; i < tracks.Length; i++)
        {
            Assert.Equal(viewModel.Games[i].SeriesIndex, tracks[i].SeriesIndex);
            Assert.Same(viewModel.Games[i].Segments, tracks[i].Segments);
        }
    });

    // 記録中の行にだけ「起動中」の札が出る
    [Fact]
    public void Layout_WithOpenSessions_ShowsTheRunningTagOnlyOnTheRunningRow() => Sta.Run(() =>
    {
        var view = Build(OpenSessions());

        Assert.Single(ShownTextBlocks(view), t => t.Text == "起動中");
    });

    // 確認が途切れたセッションの終了の欄は補助の色になる（記録中のほうは，ふつうの文字の色）
    [Fact]
    public void Layout_WithOpenSessions_MutesTheEndOfTheStalledSession() => Sta.Run(() =>
    {
        var (view, _, theme) = BuildAll(OpenSessions());
        var blocks = ShownTextBlocks(view);

        var stalledEnd = Assert.Single(blocks, t => t.Text == "→ 最後に確認 20:28:29");
        Assert.Same(theme["MutedBrush"], stalledEnd.Foreground);

        var runningEnd = Assert.Single(blocks, t => t.Text == "→ いま");
        Assert.Same(theme["InkBrush"], runningEnd.Foreground);
    });

    // 文字の色は，設計書のとおりのテーマの色（主な文字，弱い文字，補助の文字）で，枠線は「枠」の色
    [Fact]
    public void Layout_WithRows_PaintsTheTextsInTheColorsOfTheDesign() => Sta.Run(() =>
    {
        var (view, viewModel, theme) = BuildAll(OpenSessions());
        var blocks = ShownTextBlocks(view);

        void AssertAllPainted(string text, string brushKey)
        {
            var found = blocks.Where(t => t.Text == text).ToArray();
            Assert.NotEmpty(found);
            Assert.All(found, t => Assert.Same(theme[brushKey], t.Foreground));
        }

        // 主な文字
        AssertAllPainted(viewModel.DateText, "InkBrush");
        AssertAllPainted(viewModel.TotalText, "InkBrush");
        AssertAllPainted("セッション", "InkBrush");

        // 補助の文字（ラベル，見出し，目盛り，札）
        foreach (var text in new[]
        {
            "遊んだゲーム", "起動", "ゲーム", "時間", "割合", "開始", "終了", "この日の分", "0", "6", "12", "18", "24", "Steam",
        })
        {
            AssertAllPainted(text, "MutedBrush");
        }

        // 弱い文字（ボタン，「起動中」の札）
        AssertAllPainted("起動中", "Ink2Brush");
        Assert.All(Descendants<Button>(view), b => Assert.Same(theme["Ink2Brush"], b.Foreground));

        // 「起動中」の札の枠と，ボタンの枠
        var badge = Assert.Single(Descendants<Border>(view).Where(IsShown), b => b.Child is TextBlock { Text: "起動中" });
        Assert.Same(theme["AxisBrush"], badge.BorderBrush);
        Assert.All(
            Descendants<Border>(view).Where(b => b.TemplatedParent is Button),
            b => Assert.Same(theme["AxisBrush"], b.BorderBrush));
    });

    // 数字を出すところ（合計，時間，割合，時刻）は，桁がそろう書き方になる
    [Fact]
    public void Layout_WithRows_AlignsTheDigitsOfTheNumbers() => Sta.Run(() =>
    {
        var (view, viewModel, _) = BuildAll(TwoGames());
        var blocks = ShownTextBlocks(view);

        foreach (var text in new[] { viewModel.TotalText, "2:40", "64%", "12:05:40", "1:29:22" })
        {
            var found = blocks.Where(t => t.Text == text).ToArray();
            Assert.NotEmpty(found);
            Assert.All(found, t => Assert.Equal(FontNumeralAlignment.Tabular, Typography.GetNumeralAlignment(t)));
        }
    });

    // 知らせは，あるときだけ出る
    [Fact]
    public void Layout_Message_IsShownOnlyWhenThereIsOne() => Sta.Run(() =>
    {
        var withMessage = BuildAll(new DayLoadResult.NoDatabase()).View;
        var withoutMessage = BuildAll(TwoGames()).View;

        Assert.Equal(Visibility.Visible, withMessage.MessageText.Visibility);
        Assert.Equal(Visibility.Collapsed, withoutMessage.MessageText.Visibility);
    });

    // 行が多いときは，画面の中身が縦にスクロールする
    [Fact]
    public void Layout_WithManyRows_ScrollsVertically() => Sta.Run(() =>
    {
        var view = Build(TwentyGamesWithOneVeryLongName());
        var scroll = Descendants<ScrollViewer>(view).First();

        Assert.True(scroll.ScrollableHeight > 0);
        Assert.Equal(Visibility.Visible, scroll.ComputedVerticalScrollBarVisibility);
        Assert.Equal(Visibility.Collapsed, scroll.ComputedHorizontalScrollBarVisibility);
    });

    // スクロールバーも，ダークの色（つまみは「枠」の色）で描く．ふつうの明るいスクロールバーを出さない
    [Fact]
    public void Layout_WithManyRows_PaintsTheScrollBarInTheColorsOfTheTheme() => Sta.Run(() =>
    {
        var (view, _, theme) = BuildAll(TwentyGamesWithOneVeryLongName());
        var bar = Assert.Single(Descendants<ScrollBar>(view), b => b.Orientation == Orientation.Vertical);
        var thumb = Assert.Single(Descendants<Thumb>(bar));

        Assert.Same(theme["AxisBrush"], Assert.Single(Descendants<Border>(thumb)).Background);
    });

    // 行が少ないときは，スクロールしない
    [Fact]
    public void Layout_WithFewRows_DoesNotScroll() => Sta.Run(() =>
    {
        var scroll = Descendants<ScrollViewer>(Build(TwoGames())).First();

        Assert.Equal(0, scroll.ScrollableHeight);
    });

    // 名前が長いときは，名前の末尾を省略し，札（種別と「起動中」）は名前の列の中に，省略されずに残る
    [Fact]
    public void Layout_WithAVeryLongName_TrimsTheNameAndKeepsTheTagsInTheNameColumn() => Sta.Run(() =>
    {
        var view = Build(TwentyGamesWithOneVeryLongName());

        // 同じ名前は，帯の表（先）とセッションの表（後）に出る．ここで見るのは帯の表の行．
        var name = Descendants<TextBlock>(view).First(t => t.Text == VeryLongName);
        var cell = (FrameworkElement)VisualTreeHelper.GetParent(name);
        var tags = Descendants<TextBlock>(cell).Where(t => t != name && IsShown(t)).ToArray();

        Assert.Equal(TextTrimming.CharacterEllipsis, name.TextTrimming);
        Assert.Equal(190, cell.ActualWidth);
        Assert.Equal(["Steam", "起動中"], tags.Select(t => t.Text).Order(StringComparer.Ordinal));

        // 名前の列の中での，それぞれの場所．札は，名前と重ならず，列からはみ出さない．
        Rect BoundsInCell(FrameworkElement element) =>
            element.TransformToAncestor(cell).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

        var nameBounds = BoundsInCell(name);
        Assert.True(nameBounds.Width > 0);
        Assert.True(nameBounds.Right <= cell.ActualWidth + Tolerance);
        foreach (var tag in tags)
        {
            var bounds = BoundsInCell(tag);
            Assert.True(bounds.Width > 0);
            Assert.True(bounds.Left >= nameBounds.Right - Tolerance);
            Assert.True(bounds.Right <= cell.ActualWidth + Tolerance);
        }
    });
}
