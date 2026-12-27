using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using YuukaDev.PlayLedger.Viewer.Charts;
using YuukaDev.PlayLedger.Viewer.Day;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// テーマの色の名前の打ち間違いを見つける．<c>{DynamicResource 名前}</c> の名前を打ち間違えても，例外にはならず，その色が出ないだけになる
/// （マウスを載せたときの色など，ほかのテストが見ていない状態では気づけない）．
/// </summary>
public sealed class ThemeColorNamesTests
{
    /// <summary>
    /// <c>{DynamicResource 名前}</c> の名前を取り出す正規表現．<c>ResourceKey=名前</c> の書き方も拾う．
    /// 名前の位置に別の指定が入るもの（<c>{DynamicResource {x:Static ...}}</c>）は，拾わない．
    /// </summary>
    private const string DynamicResourcePattern = @"\{\s*DynamicResource\s+(?:ResourceKey\s*=\s*)?(?<name>[^\s{}]+)\s*\}";

    /// <summary>XAML のコメント（<c>&lt;!-- ... --&gt;</c>）．書き方の説明に <c>{DynamicResource 名前}</c> と書いてあることがあるが，参照ではない．</summary>
    private const string CommentPattern = @"<!--.*?-->";

    /// <summary>XAML の中の <c>{DynamicResource 名前}</c> の名前（出てきた順）．コメントの中は除く．</summary>
    private static string[] DynamicResourceNames(string xaml) =>
    [
        .. Regex.Matches(Regex.Replace(xaml, CommentPattern, string.Empty, RegexOptions.Singleline), DynamicResourcePattern, RegexOptions.CultureInvariant)
            .Select(match => match.Groups["name"].Value),
    ];

    /// <summary>画面のアプリのソースの下にある XAML のファイル．ビルドの出力（<c>bin</c>，<c>obj</c>）の下は除く．</summary>
    private static string[] ViewerXamlFiles() => RepositoryPaths.ViewerFiles("*.xaml");

    // 名前の取り出し方．ふつうの書き方と ResourceKey= の書き方を拾い，名前の位置に別の指定が入るもの，StaticResource，コメントの中は拾わない
    [Fact]
    public void DynamicResourceNames_ReadsTheNamesAndSkipsNestedSpecificationsAndComments()
    {
        const string xaml = """
            <!-- 色は {DynamicResource 名前} で参照する．
                 この行にも {DynamicResource NotThisEither} -->
            <Border Background="{DynamicResource NavSelectedBrush}" BorderBrush="{ DynamicResource  ResourceKey=AxisBrush }" />
            <Setter Property="Foreground" Value="{DynamicResource InkBrush}" /><Setter Value="{DynamicResource Ink2Brush}" />
            <Grid Background="{DynamicResource {x:Static SystemColors.ControlBrushKey}}" Tag="{StaticResource NotThis}" />
            """;

        Assert.Equal(["NavSelectedBrush", "AxisBrush", "InkBrush", "Ink2Brush"], DynamicResourceNames(xaml));
    }

    // 画面の XAML が {DynamicResource 名前} で引く名前は，どのテーマ（ThemeLoader.All）にもある
    [Fact]
    public void Xaml_EveryDynamicResourceName_ExistsInEveryTheme() => Sta.Run(() =>
    {
        var usages = ViewerXamlFiles()
            .SelectMany(path => DynamicResourceNames(File.ReadAllText(path)).Select(name => (File: Path.GetFileName(path), Name: name)))
            .ToArray();

        // 探す場所を間違えて，何も見つからないまま通ってしまわないよう，画面の XAML から名前が拾えていることを確かめておく．
        foreach (var screen in new[] { "MainWindow.xaml", "DayView.xaml" })
        {
            Assert.Contains(usages, usage => usage.File == screen);
        }

        var missing = ThemeLoader.All
            .SelectMany(theme =>
            {
                var colors = ThemeLoader.Load(theme.ResourceName);
                return usages
                    .Where(usage => !colors.Contains(usage.Name))
                    .Select(usage => $"{theme.Id}: {usage.File}: {usage.Name}");
            })
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Empty(missing);
    });

    // コードの中で，名前を文字列で引いているところ（帯の部品の縦の線，系列の色，ツールチップの色）の名前は，どのテーマにも色（ブラシ）としてある
    [Fact]
    public void TimelineTrack_EveryThemeName_IsABrushInEveryTheme() => Sta.Run(() =>
    {
        var keys = TimelineTrack.ThemeBrushKeys;

        // 名前の一覧が空や欠けのまま通ってしまわないよう，引いているはずの名前が入っていることを確かめておく．
        foreach (var key in new[] { "GridBrush", "Series1Brush", $"Series{ViewerDefaults.SeriesCount}Brush", "NavSelectedBrush", "InkBrush", "AxisBrush" })
        {
            Assert.Contains(key, keys);
        }

        var missing = ThemeLoader.All
            .SelectMany(theme =>
            {
                var colors = ThemeLoader.Load(theme.ResourceName);
                return keys.Where(key => colors[key] is not Brush).Select(key => $"{theme.Id}: {key}");
            })
            .ToArray();
        Assert.Empty(missing);
    });

    // 積み上げ棒の部品（棒，色の印，ツールチップ）が，コードの中で名前で引く色も，どのテーマにも色（ブラシ）としてある
    [Fact]
    public void ChartParts_EveryThemeName_IsABrushInEveryTheme() => Sta.Run(() =>
    {
        // 名前の一覧が空や欠けのまま通ってしまわないよう，引いているはずの名前が入っていることを確かめておく．
        foreach (var key in new[] { "Series1Brush", $"Series{ViewerDefaults.SeriesCount}Brush", "OtherBrush" })
        {
            Assert.Contains(key, StackedBar.ThemeBrushKeys);
            Assert.Contains(key, SeriesBrushes.AllKeys);
        }

        foreach (var key in new[] { "NavSelectedBrush", "InkBrush", "AxisBrush" })
        {
            Assert.Contains(key, StackedBar.ThemeBrushKeys);
            Assert.Contains(key, HoverToolTip.ThemeBrushKeys);
        }

        var keys = StackedBar.ThemeBrushKeys.Concat(SeriesBrushes.AllKeys).Concat(HoverToolTip.ThemeBrushKeys).Distinct().ToArray();
        var missing = ThemeLoader.All
            .SelectMany(theme =>
            {
                var colors = ThemeLoader.Load(theme.ResourceName);
                return keys.Where(key => colors[key] is not Brush).Select(key => $"{theme.Id}: {key}");
            })
            .ToArray();
        Assert.Empty(missing);
    });

    // どのテーマにある系列の色の数も，ViewerDefaults.SeriesCount と合っている（色を足して数を直し忘れる，数を増やして色を足し忘れる，を防ぐ）
    [Fact]
    public void EveryTheme_SeriesBrushCount_MatchesViewerDefaults() => Sta.Run(() =>
    {
        var mismatched = ThemeLoader.All
            .Select(theme => (
                Theme: theme.Id,
                Count: ThemeLoader.Load(theme.ResourceName).Keys.OfType<string>().Count(key => Regex.IsMatch(key, @"^Series\d+Brush$", RegexOptions.CultureInvariant))))
            .Where(item => item.Count != ViewerDefaults.SeriesCount)
            .Select(item => $"{item.Theme}: 系列の色が {item.Count} 個（ViewerDefaults.SeriesCount は {ViewerDefaults.SeriesCount}）")
            .ToArray();
        Assert.Empty(mismatched);
    });

    // どのテーマも，同じ名前を全部持つ（あるテーマにだけ名前がない，を防ぐ）
    [Fact]
    public void EveryTheme_HasTheSameNames() => Sta.Run(() =>
    {
        var dark = ThemeLoader.Load(ThemeLoader.Dark).Keys.OfType<string>().Order(StringComparer.Ordinal).ToArray();
        foreach (var theme in ThemeLoader.All)
        {
            Assert.Equal(dark, ThemeLoader.Load(theme.ResourceName).Keys.OfType<string>().Order(StringComparer.Ordinal).ToArray());
        }
    });
}
