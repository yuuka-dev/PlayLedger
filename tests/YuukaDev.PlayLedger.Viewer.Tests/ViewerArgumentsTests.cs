namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ViewerArgumentsTests
{
    // 受けるのは「--database ファイル」だけ．引数なしは有効で，値がない・値が空か空白だけ・余分な引数・知らない名前はすべて無効
    [Theory]
    [InlineData(new string[0], null, true)]
    [InlineData(new[] { "--database", @"X:\a\b.db" }, @"X:\a\b.db", true)]
    [InlineData(new[] { "--DATABASE", "b.db" }, "b.db", true)]
    [InlineData(new[] { "--database" }, null, false)]                    // 値がない
    [InlineData(new[] { "--database", "" }, null, false)]                // 値が空（書く側が，場所として受け付けない）
    [InlineData(new[] { "--database", "  \t" }, null, false)]            // 値が空白だけ
    [InlineData(new[] { "--database", "a.db", "extra" }, null, false)]   // 余分な引数
    [InlineData(new[] { "--other" }, null, false)]
    public void Parse_AcceptsOnlyTheDatabaseOption(string[] args, string? path, bool valid) =>
        Assert.Equal(new ViewerArguments(path, valid), ViewerArguments.Parse(args));
}
