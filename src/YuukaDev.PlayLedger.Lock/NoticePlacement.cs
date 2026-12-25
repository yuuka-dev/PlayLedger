namespace YuukaDev.PlayLedger.DepartureLock;

/// <summary>知らせの窓の置き場所．</summary>
internal static class NoticePlacement
{
    /// <summary>主モニターの，作業領域の上の端の中央．主モニターを取れないときは null（窓を出さない）．</summary>
    /// <param name="primaryWorkingArea">主モニターの作業領域．取れなければ null．</param>
    /// <param name="windowSize">窓の大きさ．</param>
    public static Rectangle? For(Rectangle? primaryWorkingArea, Size windowSize) =>
        primaryWorkingArea is { } area
            ? new Rectangle(area.Left + (area.Width - windowSize.Width) / 2, area.Top, windowSize.Width, windowSize.Height)
            : null;
}
