using System.Drawing;

namespace YuukaDev.PlayLedger.DepartureLock.Tests;

public class NoticePlacementTests
{
    // 主モニターを取れなければ（画面のロック，リモートの切断），窓は出さない
    [Fact]
    public void Placement_NoPrimaryMonitor_IsNull() => Assert.Null(NoticePlacement.For(null, new Size(600, 80)));

    // 作業領域の上の端の中央
    [Fact]
    public void Placement_IsTopCenterOfWorkingArea() => Assert.Equal(
        new Rectangle(660, 0, 600, 80), NoticePlacement.For(new Rectangle(0, 0, 1920, 1040), new Size(600, 80)));

    // タスクバーが上にある，主モニターの位置が原点でない，でも，作業領域に合わせる
    [Fact]
    public void Placement_FollowsTheWorkingAreaOrigin() => Assert.Equal(
        new Rectangle(-1260, 40, 600, 80), NoticePlacement.For(new Rectangle(-1920, 40, 1920, 1040), new Size(600, 80)));
}
