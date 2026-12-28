namespace YuukaDev.PlayLedger.Viewer.Highlights;

/// <summary>年間ハイライトの画面を作り直すときに，次の画面へ渡す状態．</summary>
/// <param name="Year">見ている年．通算は null．</param>
/// <param name="IsFollowingThisYear">今年を追いかけているか．</param>
public sealed record HighlightViewState(int? Year, bool IsFollowingThisYear);
