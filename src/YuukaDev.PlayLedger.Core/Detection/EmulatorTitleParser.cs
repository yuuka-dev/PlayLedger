using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using YuukaDev.PlayLedger.Core.Settings;

namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>ウィンドウのタイトルから読み取ったゲーム．</summary>
/// <param name="Title">ゲーム名．</param>
/// <param name="Id">ゲームの ID（タイトルに含まれているエミュレータだけ）．</param>
public sealed record ParsedTitle(string Title, string? Id);

/// <summary>
/// エミュレータのウィンドウのタイトルから，動かしているゲームを読み取る．
/// パターンはユーザーが自作できるので，壊れたパターンや終わらないパターンでも例外を出さず，
/// 「合わなかった」として扱う．
/// </summary>
public static class EmulatorTitleParser
{
    /// <summary>1 回の照合にかけてよい時間．</summary>
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>パターン文字列 → コンパイル済みの正規表現．壊れたパターンは null．</summary>
    private static readonly ConcurrentDictionary<string, Regex?> Cache = new(StringComparer.Ordinal);

    /// <summary>パターンが使えるか（正規表現として正しく，title グループがある）．</summary>
    public static bool IsUsablePattern(string pattern) =>
        !string.IsNullOrEmpty(pattern) && Cache.GetOrAdd(pattern, Compile) is not null;

    /// <summary>タイトルを順に当てて，最初に合ったものを返す．どれも合わなければ null．</summary>
    public static ParsedTitle? Parse(EmulatorKind kind, IEnumerable<string> windowTitles)
    {
        if (string.IsNullOrEmpty(kind.TitlePattern) || Cache.GetOrAdd(kind.TitlePattern, Compile) is not { } regex)
        {
            return null;
        }

        foreach (var windowTitle in windowTitles)
        {
            if (string.IsNullOrWhiteSpace(windowTitle))
            {
                continue;
            }

            try
            {
                var match = regex.Match(windowTitle);
                var title = match.Success ? match.Groups["title"].Value.Trim() : string.Empty;
                if (title.Length == 0)
                {
                    continue;
                }

                var id = match.Groups["id"].Value.Trim();
                return new ParsedTitle(title, id.Length == 0 ? null : id);
            }
            catch (RegexMatchTimeoutException)
            {
                // 時間切れは「合わなかった」として次のタイトルへ進む．
            }
        }

        return null;
    }

    private static Regex? Compile(string pattern)
    {
        try
        {
            var regex = new Regex(pattern, RegexOptions.CultureInvariant, MatchTimeout);

            // title グループのないパターンでは，ゲーム名を取り出せない．
            return regex.GetGroupNames().Contains("title") ? regex : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
