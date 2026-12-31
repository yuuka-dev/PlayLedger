namespace YuukaDev.PlayLedger.Core.DepartureLock;

public static partial class LockEngine
{
    /// <summary>最初の知らせを出したという印（<see cref="ConfirmedRound.NoticesShown"/>）．</summary>
    private const string FirstNotice = "30";

    /// <summary>最後の知らせを出したという印（<see cref="ConfirmedRound.NoticesShown"/>）．</summary>
    private const string FinalNotice = "10";

    /// <summary>
    /// 始まる前の回（外していない）の知らせを，それぞれ 1 回だけ出す．両方の時刻を過ぎていれば，最後の知らせだけを出して，
    /// 両方を出したことにする．
    /// </summary>
    private static void AnnounceDepartures(Draft draft, LockInput input)
    {
        foreach (var round in draft.Rounds.Where(round => !round.Released && round.StartUtc > input.NowUtc).ToList())
        {
            var left = round.StartUtc - input.NowUtc;
            var final = left <= LockDefaults.FinalNoticeLead;
            if (left > LockDefaults.FirstNoticeLead || round.NoticesShown.Contains(final ? FinalNotice : FirstNotice))
            {
                continue;
            }

            draft.Notices.Add(new LockNotice.Departure(
                final, (int)Math.Ceiling(left.TotalMinutes), round.StartUtc, input.ExclusiveFullscreen));
            string[] shown = final ? [FirstNotice, FinalNotice] : [FirstNotice];
            draft.UpdateRound(round.Id, current => current with { NoticesShown = [.. current.NoticesShown.Union(shown)] });
        }
    }
}
