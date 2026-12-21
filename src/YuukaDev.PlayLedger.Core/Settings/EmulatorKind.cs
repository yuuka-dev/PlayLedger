namespace YuukaDev.PlayLedger.Core.Settings;

/// <summary>エミュレータの種類．ウィンドウのタイトルからゲーム名を取り出す方法を持つ．</summary>
/// <param name="Id">種類を見分ける ID（<c>pcsx2-qt</c> など）．</param>
/// <param name="DisplayName">画面に出す名前．</param>
/// <param name="Platform">機種（PS2 など）．</param>
/// <param name="TitlePattern">
/// タイトルに当てる正規表現．名前付きグループ <c>title</c> がゲーム名，<c>id</c>（任意）がゲームの ID．
/// </param>
public sealed record EmulatorKind(string Id, string DisplayName, string Platform, string TitlePattern);
