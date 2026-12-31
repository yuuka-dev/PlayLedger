using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Viewer.Declare;

/// <summary>宣言の確認の窓に渡すもの．</summary>
/// <param name="DefaultDeparture">時刻の欄に，はじめに入れる時刻．なければ null（欄は空）．</param>
/// <param name="GameNames">宣言で止めるゲームとエミュレータの名前．</param>
/// <param name="Preview">
/// 打たれた出発の時刻から，出発の瞬間と終わりを出す．呼んだ時点の「いま」で出す．
/// 返す <see cref="DeclarePreview.EndUtc"/> は，画面に出すタイムゾーンの時差で持つ（瞬間は同じ）．窓は，その時計の値をそのまま出す．
/// </param>
public sealed record DeclareDialogRequest(TimeOnly? DefaultDeparture, IReadOnlyList<string> GameNames, Func<TimeOnly, DeclarePreview> Preview);

/// <summary>宣言の確認の窓への窓口．UI のスレッドから呼ぶ（窓を出している間，呼んだ所へは戻らない）．テストは代役を使う．</summary>
public interface IDeclareDialog
{
    /// <summary>確認の窓を出して，宣言する出発の時刻を返す．やめたら null．</summary>
    /// <param name="request">窓に出すもの．</param>
    TimeOnly? Ask(DeclareDialogRequest request);
}
