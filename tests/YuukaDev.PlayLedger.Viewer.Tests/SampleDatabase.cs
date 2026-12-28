using System.Globalization;
using System.IO;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Sessions;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>手で動かす確認と，重さを測るための，見本のデータベースを作る．中身は，毎回同じ（乱数の種を固定する）．</summary>
public static class SampleDatabase
{
    private const int GameCount = 12;
    private const int RandomSeed = 20261229;

    /// <summary>
    /// <paramref name="path"/> に，<paramref name="lastDay"/> までの <paramref name="years"/> 年ぶんの記録を作る（UTC の日付で）．
    /// 最初の日は，<paramref name="lastDay"/> の年を含めて <paramref name="years"/> 年さかのぼった年の 1 月 1 日
    /// （最後の年より前は，どれも 1 年ぶんそろう）．
    /// ゲームは 12 本（名前は <c>Sample Game 01</c> から <c>Sample Game 12</c>．Steam と，エミュレータ（機種は <c>PS2</c>）を混ぜる）．
    /// 1 日に 0〜20 個のセッション．遊ばない日，20 日を超える連続，年をまたぐ連続，日をまたぐセッション，同時に動く 2 本を含む．
    /// 遊ぶゲームは，時期で入れ替わる（1 年ぶんそろう年は，月の上位 2 本に入るゲームが，8 本を超える）．
    /// </summary>
    /// <param name="path">作るデータベースの場所．</param>
    /// <param name="lastDay">記録のいちばん新しい日．この日より後に終わるセッションは作らない．</param>
    /// <param name="years">何年ぶん作るか（1 以上）．</param>
    /// <exception cref="IOException"><paramref name="path"/> に，すでにファイルがある（本物や，前に作ったものを，書き換えない）．</exception>
    public static void Create(string path, DateOnly lastDay, int years)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(years, 1);
        if (File.Exists(path))
        {
            throw new IOException($"すでにファイルがあるので，作りません: {path}");
        }

        var firstDay = new DateOnly(lastDay.Year - years + 1, 1, 1);
        var random = new Random(RandomSeed);

        // 遊ぶ日を，先に決める（日をまたぐセッションは，次の日も遊ぶ日のときだけ作り，遊ばない日を保つ）．
        var plays = Enumerable.Range(0, lastDay.DayNumber - firstDay.DayNumber + 1)
            .Select(offset => IsPlayDay(firstDay.AddDays(offset), random))
            .ToArray();

        using var db = PlayLedgerDatabase.Open(path);

        // まとめて 1 回で書く（1 行ずつ確定すると，10 年ぶんは時間がかかりすぎる）．
        using var transaction = db.Connection.BeginTransaction();
        var games = CreateGames(db, StartOf(firstDay));
        var sessions = new SessionRepository(db);

        for (var offset = 0; offset < plays.Length; offset++)
        {
            if (!plays[offset])
            {
                continue;
            }

            var date = firstDay.AddDays(offset);
            var continuesToNextDay = offset + 1 < plays.Length && plays[offset + 1];
            foreach (var (game, start, end) in SessionsOf(date, continuesToNextDay, random))
            {
                sessions.Close(sessions.Insert(games[game].Id, start, start, SessionOrigin.Recorded).Id, end);
            }
        }

        transaction.Commit();
    }

    private static DateTimeOffset StartOf(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    /// <summary>12 本のゲームを作る．3 本に 1 本がエミュレータ．</summary>
    private static Game[] CreateGames(PlayLedgerDatabase db, DateTimeOffset createdUtc)
    {
        var repository = new GameRepository(db);
        return Enumerable.Range(1, GameCount)
            .Select(number =>
            {
                var name = string.Create(CultureInfo.InvariantCulture, $"Sample Game {number:00}");
                return number % 3 == 0
                    ? repository.GetOrCreate(new GameKey(GameKind.Emulator, $"PS2|{name}"), name, "PS2", createdUtc)
                    : repository.GetOrCreate(
                        new GameKey(GameKind.Steam, number.ToString(CultureInfo.InvariantCulture)), name, null, createdUtc);
            })
            .ToArray();
    }

    /// <summary>
    /// 遊ぶ日か．夏（7-20〜8-15）と年末年始（12-15〜1-15）は，毎日遊ぶ（20 日を超える連続と，年をまたぐ連続になる）．
    /// 4 月の 1 日と 2 日は遊ばない．ほかは，ときどき遊ばない．
    /// </summary>
    private static bool IsPlayDay(DateOnly date, Random random)
    {
        var alwaysPlays = (date.Month, date.Day) is (7, >= 20) or (8, <= 15) or (12, >= 15) or (1, <= 15);
        if (alwaysPlays)
        {
            return true;
        }

        return !(date.Month == 4 && date.Day <= 2) && random.Next(100) >= 15;
    }

    /// <summary>
    /// その日のセッション（ゲームの位置，始まり，終わり）．1〜20 個（平均は約 10 個．設計書の重さの見込みと同じくらい）．
    /// その月の中心の 2 本は長く遊び，ほかは短く遊ぶ（中心の 2 本は月ごとに替わる）．
    /// </summary>
    private static List<(int Game, DateTimeOffset Start, DateTimeOffset End)> SessionsOf(
        DateOnly date, bool continuesToNextDay, Random random)
    {
        var month = (date.Year * 12) + date.Month - 1;
        var main = month % GameCount;
        var second = (month + 5) % GameCount;
        var others = Enumerable.Range(0, GameCount).Where(game => game != main && game != second).ToArray();

        var count = random.Next(1, 21);
        var dayStart = StartOf(date);
        var cursor = dayStart.AddMinutes(random.Next(60, 8 * 60));
        var result = new List<(int Game, DateTimeOffset Start, DateTimeOffset End)>(count);

        // 日をまたぐ 1 個は，大みそか（年をまたぐ）と土曜に，その日の数の中で作る．
        var crosses = continuesToNextDay && count >= 2
            && ((date.Month == 12 && date.Day == 31) || date.DayOfWeek == DayOfWeek.Saturday);

        for (var i = 0; i < count - (crosses ? 1 : 0); i++)
        {
            // 1 個だけの日は，中心の 2 本を，日ごとに交互にする．
            var game = i switch
            {
                0 => count == 1 && date.Day % 2 == 0 ? second : main,
                1 => second,
                _ => others[random.Next(others.Length)],
            };
            var minutes = i switch
            {
                0 => random.Next(60, 121),
                1 => random.Next(40, 91),
                _ => random.Next(5, 16),
            };

            // 日曜は，2 本目を，1 本目の途中で始める（同時に動く 2 本）．
            var start = i == 1 && date.DayOfWeek == DayOfWeek.Sunday ? result[0].Start.AddMinutes(10) : cursor;
            var end = start.AddMinutes(minutes);
            result.Add((game, start, end));
            cursor = (end > cursor ? end : cursor).AddMinutes(random.Next(1, 11));
        }

        if (crosses)
        {
            var start = dayStart.AddHours(23).AddMinutes(30);
            result.Add((others[random.Next(others.Length)], start, start.AddHours(1)));
        }

        return result;
    }
}
