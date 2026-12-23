using System.IO;
using Microsoft.Data.Sqlite;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 「読めなかった」として扱う例外の見分け方（読み元と，起動のときの言語の読み込みが，同じものを使う）．
/// </summary>
public sealed class ReadFailureTests
{
    // ファイルやデータベースの問題と，データの中の値が範囲外・形が違うときの例外は，「読めなかった」として扱う
    [Fact]
    public void Is_ProblemsOfTheFileAndOfTheValuesInIt_IsTrue()
    {
        Exception[] failures =
        [
            new SqliteException("database is locked", 5),
            new IOException(),
            new UnauthorizedAccessException(),
            new InvalidOperationException(),
            new DatabaseVersionMismatchException(2, 1),
            new ArgumentException("範囲外"),
            new ArgumentOutOfRangeException("milliseconds"),
            new FormatException(),
            new InvalidCastException(),
            new OverflowException(),
        ];

        Assert.All(failures, failure => Assert.True(ReadFailure.Is(failure), failure.GetType().Name));
    }

    // プログラムの誤りと思われる例外まで，読めなかったことにして隠さない（Exception 全部を受けない）
    [Fact]
    public void Is_ExceptionsThatLookLikeBugs_IsFalse()
    {
        Exception[] others =
        [
            new Exception("ただの例外"),
            new NullReferenceException(),
            new IndexOutOfRangeException(),
            new NotSupportedException(),
            new NotImplementedException(),
            new TimeoutException(),
        ];

        Assert.All(others, other => Assert.False(ReadFailure.Is(other), other.GetType().Name));
    }

    // ログに書く 1 行の，例外の部分は「型: 内容」（型が分かれば，内容だけでは辿れない原因も辿れる）
    [Fact]
    public void Describe_Exception_IsTheTypeAndTheMessage() =>
        Assert.Equal("FormatException: 形が違う", ReadFailure.Describe(new FormatException("形が違う")));
}
