namespace YuukaDev.PlayLedger.Viewer;

/// <summary>起動引数．受けるのは <c>--database ファイル</c> だけ．</summary>
/// <param name="DatabasePath">指定されたデータベースの場所．指定がないとき，または引数が正しくないときは null．</param>
/// <param name="IsValid">引数の書き方が正しい．</param>
public sealed record ViewerArguments(string? DatabasePath, bool IsValid)
{
    private const string DatabaseOption = "--database";

    /// <summary>
    /// 起動引数を読む．引数なしは <c>(null, true)</c>，<c>--database 値</c>（名前の大文字小文字は区別しない）は <c>(値, true)</c>．
    /// それ以外（値がない，値が空か空白だけ，余分な引数，知らない名前）は <c>(null, false)</c>．
    /// 値が空か空白だけのものを場所として受け付けないのは，書く側（<c>PlayLedgerDatabase.Open</c>）が <see cref="ArgumentException"/> を外へ出すため（入口で止める）．
    /// </summary>
    /// <param name="args">起動引数．</param>
    public static ViewerArguments Parse(IReadOnlyList<string> args) => args switch
    {
        [] => new ViewerArguments(null, true),
        [var name, var value] when string.Equals(name, DatabaseOption, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(value)
            => new ViewerArguments(value, true),
        _ => new ViewerArguments(null, false),
    };
}
