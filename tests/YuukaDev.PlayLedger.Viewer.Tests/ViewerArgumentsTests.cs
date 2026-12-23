namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ViewerArgumentsTests
{
    // 受けるのは「--database ファイル」だけ．引数なしは有効で，値がない・余分な引数・知らない名前はすべて無効
    [Theory]
    [InlineData(new string[0], null, true)]
    [InlineData(new[] { "--database", @"X:\a\b.db" }, @"X:\a\b.db", true)]
    [InlineData(new[] { "--DATABASE", "b.db" }, "b.db", true)]
    [InlineData(new[] { "--database" }, null, false)]                    // 値がない
    [InlineData(new[] { "--database", "a.db", "extra" }, null, false)]   // 余分な引数
    [InlineData(new[] { "--other" }, null, false)]
    public void Parse_AcceptsOnlyTheDatabaseOption(string[] args, string? path, bool valid) =>
        Assert.Equal(new ViewerArguments(path, valid), ViewerArguments.Parse(args));
}
