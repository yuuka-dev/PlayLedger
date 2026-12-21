namespace YuukaDev.PlayLedger.Core.Steam;

/// <summary>Steam のライブラリに入っているアプリ 1 つ．</summary>
/// <param name="AppId">Steam の appid．</param>
/// <param name="Name">ゲームの名前．</param>
/// <param name="InstallDir"><c>steamapps\common</c> の下のフォルダ名．</param>
public sealed record SteamApp(string AppId, string Name, string InstallDir);
