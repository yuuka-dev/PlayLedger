using System.Diagnostics;
using System.Globalization;
using System.IO;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Viewer.Highlights;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class SampleDatabaseTests
{
    /// <summary>見本を書き出す場所を入れる環境変数．入っていなければ，書き出しのテストは飛ばす．</summary>
    private const string ExportPathVariable = "PLAYLEDGER_SAMPLE_DB";

    /// <summary>重さを測った結果を書くファイルの名前．データベースと同じフォルダに書く．</summary>
    private const string TimingFileName = "sample-timing.txt";

    /// <summary>テストで作る 2 年ぶんの，いちばん新しい日（2025 年と 2026 年が，どちらも 1 年ぶんそろう）．</summary>
    private static readonly DateOnly LastDay = new(2026, 12, 31);

    private static readonly DateTimeOffset AfterLastDay = new(2026, 12, 31, 23, 59, 0, TimeSpan.Zero);

    // 2 年ぶん作ると，画面の読み元で，それぞれの年（月の棒が 12 本）と通算（年の棒が 2 本）が読める
    [Fact]
    public void Create_TwoYears_CanBeReadAsYearsAndAllTime()
    {
        using var folder = new TempFolder();
        var path = folder.File("sample.db");

        SampleDatabase.Create(path, LastDay, 2);

        foreach (var year in new[] { 2025, 2026 })
        {
            var report = Read(path, year);
            Assert.Equal(12, report.Buckets.Count);
            Assert.All(report.Buckets, bucket => Assert.True(bucket.Total > TimeSpan.Zero));
            Assert.Equal(new DateOnly(2025, 1, 1), report.FirstRecordedDay);
        }

        Assert.Equal([2025, 2026], Read(path, null).Buckets.Select(bucket => bucket.First.Year));
    }

    // 手で確かめたい形が入っている: 12 本（Steam と PS2），1 日に 0〜20 個，遊ばない日，日をまたぐ，年をまたぐ，同時に動く 2 本
    [Fact]
    public void Create_TwoYears_ContainsTheSituationsToCheck()
    {
        using var folder = new TempFolder();
        var path = folder.File("sample.db");

        SampleDatabase.Create(path, LastDay, 2);

        var (games, sessions) = ReadRows(path);
        Assert.Equal(
            Enumerable.Range(1, 12).Select(number => string.Create(CultureInfo.InvariantCulture, $"Sample Game {number:00}")),
            games.Select(game => game.DisplayName));
        Assert.Contains(games, game => game.Key.Kind == GameKind.Steam);
        Assert.Contains(games, game => game.Key.Kind == GameKind.Emulator && game.Platform == "PS2");

        var perDay = sessions.GroupBy(session => DateOf(session.StartUtc)).ToDictionary(group => group.Key, group => group.Count());
        Assert.InRange(perDay.Values.Max(), 12, 20);
        Assert.True(perDay.Count < 730, "遊ばない日がない");
        Assert.All(sessions, session => Assert.True(DateOf(session.EndUtc!.Value) <= LastDay));
        Assert.Contains(sessions, session => DateOf(session.StartUtc) != DateOf(session.EndUtc!.Value));
        Assert.Contains(sessions, session => DateOf(session.StartUtc).Year == 2025 && DateOf(session.EndUtc!.Value).Year == 2026);
        Assert.Contains(
            sessions.Zip(sessions.Skip(1)),
            pair => pair.First.GameId != pair.Second.GameId && pair.Second.StartUtc < pair.First.EndUtc);
    }

    // 月の棒を足すと年の合計になり，年の合計を足すと通算の合計になる
    [Fact]
    public void Create_TwoYears_MonthsAddUpToTheYearAndYearsToAllTime()
    {
        using var folder = new TempFolder();
        var path = folder.File("sample.db");

        SampleDatabase.Create(path, LastDay, 2);

        var years = new[] { Read(path, 2025), Read(path, 2026) };
        var allTime = Read(path, null);
        Assert.All(years, year => Assert.Equal(year.Total, Sum(year.Buckets.Select(bucket => bucket.Total))));
        Assert.Equal(allTime.Total, Sum(years.Select(year => year.Total)));
        Assert.Equal(years.Select(year => year.Total), allTime.Buckets.Select(bucket => bucket.Total));
    }

    // 色を持たないゲームが 1 本以上ある（どの年も，月の上位 2 本に入るゲームが 8 本を超える）．最長連続は 20 日を超え，通算の連続は年をまたぐ
    [Fact]
    public void Create_TwoYears_HasMoreThanSevenCandidatesAndALongStreak()
    {
        using var folder = new TempFolder();
        var path = folder.File("sample.db");

        SampleDatabase.Create(path, LastDay, 2);

        var (_, sessions) = ReadRows(path);
        foreach (var year in new[] { 2025, 2026 })
        {
            var candidates = sessions
                .Where(session => DateOf(session.StartUtc).Year == year)
                .GroupBy(session => DateOf(session.StartUtc).Month)
                .SelectMany(month => month
                    .GroupBy(session => session.GameId)
                    .OrderByDescending(game => game.Sum(session => (session.EndUtc!.Value - session.StartUtc).Ticks))
                    .Take(2)
                    .Select(game => game.Key))
                .Distinct()
                .Count();
            Assert.True(candidates > 8, $"{year} 年の，月の上位 2 本に入るゲームが {candidates} 本");

            var report = Read(path, year);
            Assert.Contains(report.Games, row => row.SeriesIndex is null);
            Assert.True(report.LongestStreak!.Days > 20);
        }

        var allTime = Read(path, null);
        Assert.Contains(allTime.Games, row => row.SeriesIndex is null);
        var yearEnd = new DateOnly(2025, 12, 31);
        var played = sessions.Select(session => DateOf(session.StartUtc)).ToHashSet();
        Assert.All(Enumerable.Range(-16, 32), offset => Assert.Contains(yearEnd.AddDays(offset), played));
    }

    // 2 回作ると，同じ中身になる
    [Fact]
    public void Create_Twice_MakesTheSameContent()
    {
        using var folder = new TempFolder();
        var first = folder.File("first.db");
        var second = folder.File("second.db");

        SampleDatabase.Create(first, LastDay, 2);
        SampleDatabase.Create(second, LastDay, 2);

        var one = Read(first, null);
        var other = Read(second, null);
        Assert.Equal((one.Total, one.Launches), (other.Total, other.Launches));
        Assert.Equal(ReadRows(first).Sessions, ReadRows(second).Sessions);
    }

    // すでにファイルがある場所には作らない（中身にも触らない）
    [Fact]
    public void Create_WhenTheFileExists_ThrowsAndLeavesItAsItIs()
    {
        using var folder = new TempFolder();
        var path = folder.File("sample.db");
        File.WriteAllText(path, "keep");

        Assert.Throws<IOException>(() => SampleDatabase.Create(path, LastDay, 1));

        Assert.Equal("keep", File.ReadAllText(path));
    }

    // 書き出しは，データベースと，同じフォルダの測った結果（今年と通算を 3 回ずつ）を作る．一時フォルダで，通り道を確かめる
    [Fact]
    public void Export_IntoATemporaryFolder_WritesTheDatabaseAndTheTimingFile()
    {
        using var folder = new TempFolder();
        var path = folder.File("sample.db");

        Export(path, TestData.Now, 1);

        Assert.True(File.Exists(path));
        var lines = File.ReadAllLines(folder.File(TimingFileName));
        Assert.StartsWith("sessions: ", lines[0], StringComparison.Ordinal);
        Assert.Equal(3, lines.Count(line => line.StartsWith("year 2026: ", StringComparison.Ordinal)));
        Assert.Equal(3, lines.Count(line => line.StartsWith("all time: ", StringComparison.Ordinal)));
    }

    // 手で動かす確認のための書き出し．環境変数に場所を入れたときだけ動く．かかった時間は書くだけで，合否は決めない
    [Fact]
    public void Export_WhenAPathIsGiven_WritesTenYearsAndTheTimings()
    {
        var path = Environment.GetEnvironmentVariable(ExportPathVariable);
        Assert.SkipUnless(!string.IsNullOrEmpty(path), $"{ExportPathVariable} に書き出す場所が入っていないため");

        Export(Path.GetFullPath(path!), TimeProvider.System.GetUtcNow(), 10);
    }

    /// <summary>
    /// <paramref name="path"/> に，今日（UTC）までの見本を作り，今年と通算を 3 回ずつ読んで，
    /// セッションの数と，かかった時間（ミリ秒）を，同じフォルダの <see cref="TimingFileName"/> に書く．
    /// </summary>
    private static void Export(string path, DateTimeOffset nowUtc, int years)
    {
        SampleDatabase.Create(path, DateOnly.FromDateTime(nowUtc.UtcDateTime), years);

        // 画面と同じ読み元（開いて，読んで，集計して，閉じる）の時間を測る．タイムゾーンも，画面と同じ．
        var source = new DatabaseHighlightReportSource(
            path, TimeZoneInfo.Local, TestData.StalledAfter, ViewerDefaults.SeriesCount, _ => { });
        var thisYear = DayRange.DateOf(nowUtc, TimeZoneInfo.Local).Year;
        var lines = new List<string> { string.Create(CultureInfo.InvariantCulture, $"sessions: {ReadRows(path).Sessions.Count}") };
        foreach (var (label, year) in new (string, int?)[] { ($"year {thisYear}", thisYear), ("all time", null) })
        {
            for (var i = 0; i < 3; i++)
            {
                var elapsed = Stopwatch.StartNew();
                var result = source.Load(year, nowUtc);
                elapsed.Stop();
                Assert.IsType<HighlightLoadResult.Loaded>(result);
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"{label}: {elapsed.ElapsedMilliseconds} ms"));
            }
        }

        File.WriteAllLines(Path.Combine(Path.GetDirectoryName(path)!, TimingFileName), lines);
    }

    private static HighlightReport Read(string path, int? year)
    {
        var source = new DatabaseHighlightReportSource(
            path, TimeZoneInfo.Utc, TestData.StalledAfter, ViewerDefaults.SeriesCount, _ => { });
        return Assert.IsType<HighlightLoadResult.Loaded>(source.Load(year, AfterLastDay)).Report;
    }

    /// <summary>ゲームと，全部のセッション（始まった順）．</summary>
    private static (IReadOnlyList<Game> Games, IReadOnlyList<Session> Sessions) ReadRows(string path)
    {
        using var db = PlayLedgerDatabase.OpenReadOnly(path)!;
        var sessions = new SessionRepository(db).GetOverlapping(
            new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero));
        return (new GameRepository(db).GetAll(), sessions);
    }

    private static DateOnly DateOf(DateTimeOffset utc) => DateOnly.FromDateTime(utc.UtcDateTime);

    private static TimeSpan Sum(IEnumerable<TimeSpan> times) => TimeSpan.FromTicks(times.Sum(time => time.Ticks));
}
