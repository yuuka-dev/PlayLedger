using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// テスト用の，選ぶ窓と確認の窓．本物の窓は出さない．
/// 次に返す値（<see cref="NextFolder"/>，<see cref="NextExe"/>，<see cref="ConfirmAnswer"/>）は，テストから入れておく．
/// 入れた値は，テストが替えるまで，何度聞かれても返す（取り消しの真似は，null を入れる）．
/// 聞かれた文（<see cref="Confirmations"/>），ファイルの種類の欄の名前（<see cref="ExeFilterLabels"/>），呼ばれた回数を覚える．
/// 窓は，画面のスレッドからだけ呼ばれるので，ほかのスレッドから触っても壊れないようにはしていない．
/// </summary>
public sealed class FakeSettingsDialogs : ISettingsDialogs
{
    /// <summary><see cref="PickFolder"/> が返す場所．null は，取り消した．</summary>
    public string? NextFolder { get; set; }

    /// <summary><see cref="PickExe"/> が返す exe の場所．null は，取り消した．</summary>
    public string? NextExe { get; set; }

    /// <summary><see cref="Confirm"/> が返す答え．true は「はい」．最初は「いいえ」．</summary>
    public bool ConfirmAnswer { get; set; }

    /// <summary>聞かれた文．聞かれた順．</summary>
    public List<string> Confirmations { get; } = [];

    /// <summary><see cref="PickExe"/> に渡された，ファイルの種類の欄の名前．呼ばれた順．</summary>
    public List<string> ExeFilterLabels { get; } = [];

    /// <summary><see cref="PickFolder"/> が呼ばれた回数．</summary>
    public int PickFolderCalls { get; private set; }

    /// <summary><see cref="PickExe"/> が呼ばれた回数．</summary>
    public int PickExeCalls { get; private set; }

    /// <summary><see cref="Confirm"/> が呼ばれた回数．</summary>
    public int ConfirmCalls { get; private set; }

    /// <inheritdoc />
    public string? PickFolder()
    {
        PickFolderCalls++;
        return NextFolder;
    }

    /// <inheritdoc />
    public string? PickExe(string filterLabel)
    {
        PickExeCalls++;
        ExeFilterLabels.Add(filterLabel);
        return NextExe;
    }

    /// <inheritdoc />
    public bool Confirm(string message)
    {
        ConfirmCalls++;
        Confirmations.Add(message);
        return ConfirmAnswer;
    }
}
