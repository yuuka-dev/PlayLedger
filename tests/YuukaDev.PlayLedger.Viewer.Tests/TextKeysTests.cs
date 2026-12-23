using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 画面のソースに文字列で書いた，文言のキーの打ち間違いを見つける．
/// <c>Localizer</c> は，キーがなければ，例外にせず，キーそのものを返すので，打ち間違えても，画面にキーがそのまま出るだけで，何も落ちない
/// （起動の手順（<c>App</c>）のキーは，起動しないと通らないので，なおさら気づけない）．
/// </summary>
public sealed class TextKeysTests
{
    /// <summary>XAML の <c>{l:Text キー}</c> のキー．</summary>
    private const string XamlKeyPattern = @"\{\s*l:Text\s+(?<key>[^\s{}]+)\s*\}";

    /// <summary>
    /// C# の文言の引き方のキー．<c>Texts.Current["キー"]</c>，<c>_text["キー"]</c>，<c>text["キー"]</c>（インデクサ）と，
    /// <c>Format("キー", …)</c>（画面の裏側の，値を差し込む文言）．<c>string.Format("書式", …)</c> は，キーではないので拾わない．
    /// </summary>
    private const string CSharpKeyPattern =
        "(?:Texts\\.Current|_text|\\btext)\\s*\\[\\s*\"(?<key>[^\"]+)\"\\s*\\]|(?<![\\w.])Format\\(\\s*\"(?<key>[^\"]+)\"";

    /// <summary>XAML のコメント．書き方の説明に <c>{l:Text キー}</c> と書いてあることがあるが，参照ではない．</summary>
    private const string XamlCommentPattern = "<!--.*?-->";

    /// <summary>C# の，<c>/* … */</c> の形のコメント．</summary>
    private const string BlockCommentPattern = @"/\*.*?\*/";

    /// <summary>C# の，<c>//</c>（<c>///</c> も）から行末までのコメント．</summary>
    private const string LineCommentPattern = @"//[^\r\n]*";

    /// <summary>XAML の中の，<c>{l:Text キー}</c> のキー（出てきた順）．コメントの中は除く．</summary>
    private static string[] XamlKeys(string xaml) =>
        Keys(Regex.Replace(xaml, XamlCommentPattern, string.Empty, RegexOptions.Singleline), XamlKeyPattern);

    /// <summary>C# の中の，文言を引くキー（出てきた順）．コメントの中は除く．</summary>
    private static string[] CSharpKeys(string source) =>
        Keys(Regex.Replace(Regex.Replace(source, BlockCommentPattern, string.Empty, RegexOptions.Singleline), LineCommentPattern, string.Empty), CSharpKeyPattern);

    private static string[] Keys(string text, string pattern) =>
    [
        .. Regex.Matches(text, pattern, RegexOptions.CultureInvariant).Select(match => match.Groups["key"].Value),
    ];

    /// <summary>ja.json の，すべてのキー．出荷するもの（アセンブリに埋め込んだもの）を読む．</summary>
    private static HashSet<string> JapaneseKeys()
    {
        using var stream = typeof(Localizer).Assembly.GetManifestResourceStream($"PlayLedger.Strings.{Languages.Japanese}.json");
        Assert.NotNull(stream);
        var strings = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
        Assert.NotNull(strings);
        return [.. strings.Keys];
    }

    // キーの取り出し方．XAML は {l:Text キー}，C# は Texts.Current["…"]，_text["…"]，Format("…", …) の書き方を拾い，
    // コメントの中と，キーではない string.Format の書式は拾わない
    [Fact]
    public void Keys_ReadsEachWayOfWritingAndSkipsCommentsAndPlainFormats()
    {
        const string xaml = """
            <!-- 文言は {l:Text 例のキー} で引く -->
            <Button ToolTip="{l:Text viewer.a}" Content="{ l:Text   viewer.b }" />
            <TextBlock Text="{Binding Name}" />
            """;
        const string csharp = """
            // _text["viewer.in_line_comment"]
            var a = Texts.Current["viewer.c"];
            var b = _text["viewer.d"] + text["viewer.e"] + context["viewer.not_a_text"];
            var c = Format("viewer.f", 1) + string.Format("{0}", 1) + Format(key, 2);
            /* Format("viewer.in_block_comment") */
            """;

        Assert.Equal(["viewer.a", "viewer.b"], XamlKeys(xaml));
        Assert.Equal(["viewer.c", "viewer.d", "viewer.e", "viewer.f"], CSharpKeys(csharp));
    }

    // 画面のソース（XAML と C#）に書いた文言のキーは，どれも ja.json にある
    [Fact]
    public void Sources_EveryTextKey_ExistsInJapanese()
    {
        var known = JapaneseKeys();
        var usages = RepositoryPaths.ViewerFiles("*.xaml")
            .SelectMany(path => XamlKeys(File.ReadAllText(path)).Select(key => (File: Path.GetFileName(path), Key: key)))
            .Concat(RepositoryPaths.ViewerFiles("*.cs")
                .SelectMany(path => CSharpKeys(File.ReadAllText(path)).Select(key => (File: Path.GetFileName(path), Key: key))))
            .ToArray();

        // 探す場所を間違えて，何も見つからないまま通ってしまわないよう，どの書き方も，キーが拾えていることを確かめておく．
        foreach (var file in new[] { "DayView.xaml", "DayViewModel.cs", "App.xaml.cs" })
        {
            Assert.Contains(usages, usage => usage.File == file);
        }

        var missing = usages
            .Where(usage => !known.Contains(usage.Key))
            .Select(usage => $"{usage.File}: {usage.Key}")
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Empty(missing);
    }
}
