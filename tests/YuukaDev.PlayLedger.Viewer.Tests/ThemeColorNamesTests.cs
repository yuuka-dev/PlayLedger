using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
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
    private static string[] ViewerXamlFiles()
    {
        var root = RepositoryPaths.ViewerSource();
        return
        [
            .. Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories).Where(path =>
            {
                var topFolder = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar)[0];
                return topFolder is not ("bin" or "obj");
            }),
        ];
    }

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

    // 画面の XAML が {DynamicResource 名前} で引く名前は，どれもダークのテーマ（Themes/Dark.xaml）にある
    [Fact]
    public void Xaml_EveryDynamicResourceName_ExistsInTheDarkTheme() => Sta.Run(() =>
    {
        var theme = ThemeLoader.Load(ThemeLoader.Dark);
        var usages = ViewerXamlFiles()
            .SelectMany(path => DynamicResourceNames(File.ReadAllText(path)).Select(name => (File: Path.GetFileName(path), Name: name)))
            .ToArray();

        // 探す場所を間違えて，何も見つからないまま通ってしまわないよう，画面の XAML から名前が拾えていることを確かめておく．
        foreach (var screen in new[] { "MainWindow.xaml", "DayView.xaml" })
        {
            Assert.Contains(usages, usage => usage.File == screen);
        }

        var missing = usages
            .Where(usage => !theme.Contains(usage.Name))
            .Select(usage => $"{usage.File}: {usage.Name}")
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Empty(missing);
    });

    // コードの中で，名前を文字列で引いているところ（帯の部品の縦の線，系列の色，ツールチップの色）の名前は，どれもテーマにある色（ブラシ）
    [Fact]
    public void TimelineTrack_EveryThemeName_IsABrushInTheDarkTheme() => Sta.Run(() =>
    {
        var theme = ThemeLoader.Load(ThemeLoader.Dark);
        var keys = TimelineTrack.ThemeBrushKeys;

        // 名前の一覧が空や欠けのまま通ってしまわないよう，引いているはずの名前が入っていることを確かめておく．
        foreach (var key in new[] { "GridBrush", "Series1Brush", $"Series{ViewerDefaults.SeriesCount}Brush", "NavSelectedBrush", "InkBrush", "AxisBrush" })
        {
            Assert.Contains(key, keys);
        }

        var missing = keys.Where(key => theme[key] is not Brush).ToArray();
        Assert.Empty(missing);
    });

    // テーマにある系列の色の数と，ViewerDefaults.SeriesCount が合っている（色を足して数を直し忘れる，数を増やして色を足し忘れる，を防ぐ）
    [Fact]
    public void Theme_SeriesBrushCount_MatchesViewerDefaults() => Sta.Run(() =>
    {
        var theme = ThemeLoader.Load(ThemeLoader.Dark);

        var seriesBrushCount = theme.Keys.OfType<string>().Count(key => Regex.IsMatch(key, @"^Series\d+Brush$", RegexOptions.CultureInvariant));

        Assert.Equal(ViewerDefaults.SeriesCount, seriesBrushCount);
    });
}
