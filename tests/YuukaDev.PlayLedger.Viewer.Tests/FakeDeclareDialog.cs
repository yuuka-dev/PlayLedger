using YuukaDev.PlayLedger.Viewer.Declare;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// テスト用の，宣言の確認の窓．本物の窓は出さない．返す時刻（<see cref="Answer"/>．null は「やめた」）は，テストから入れておく．
/// 渡されたもの（<see cref="Requests"/>）を，呼ばれた順に覚える．
/// </summary>
public sealed class FakeDeclareDialog : IDeclareDialog
{
    /// <summary>窓が返す出発の時刻．null は，やめた．</summary>
    public TimeOnly? Answer { get; set; }

    /// <summary>窓に渡されたもの．呼ばれた順．</summary>
    public List<DeclareDialogRequest> Requests { get; } = [];

    /// <inheritdoc />
    public TimeOnly? Ask(DeclareDialogRequest request)
    {
        Requests.Add(request);
        return Answer;
    }
}
