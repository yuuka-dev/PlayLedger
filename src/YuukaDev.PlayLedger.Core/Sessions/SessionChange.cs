using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.Sessions;

/// <summary>セッションに起きた変化の種類．</summary>
public enum SessionChangeKind
{
    /// <summary>新しく始まった．</summary>
    Opened,

    /// <summary>短い中断のあと，同じセッションとしてつないだ．</summary>
    Reopened,

    /// <summary>終わった．</summary>
    Closed,
}

/// <summary>セッションに起きた変化 1 件．ログに書くために返す．</summary>
/// <param name="Kind">変化の種類．</param>
/// <param name="Game">対象のゲーム．</param>
/// <param name="Session">変化のあとのセッション．</param>
public sealed record SessionChange(SessionChangeKind Kind, Game Game, Session Session);
