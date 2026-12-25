using YuukaDev.PlayLedger.Core.Settings;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>記録の設定を読んだ結果．</summary>
public abstract record RecorderSettingsRead
{
    /// <summary>読めた．データベースがまだないときは，既定の設定．</summary>
    /// <param name="Settings">読んだ設定．</param>
    /// <param name="Warnings">読んだ設定の，「このままでは記録されない」書き方の注意．</param>
    public sealed record Loaded(RecorderSettings Settings, IReadOnlyList<SettingsWarning> Warnings) : RecorderSettingsRead;

    /// <summary>読めなかった（開けない，版が違う，途中で失敗した）．理由はログにある．</summary>
    public sealed record Failed : RecorderSettingsRead;
}

/// <summary>変更を保存しようとした結果の種類．</summary>
public enum SaveOutcome
{
    /// <summary>保存した．</summary>
    Saved,

    /// <summary>変更を当てなかったので，保存していない（理由は <see cref="UpdateResult.Rejection"/>）．</summary>
    NotSaved,

    /// <summary>開けない・書けないので，保存できなかった（理由はログにある）．</summary>
    Failed,
}

/// <summary>変更を保存しようとした結果．</summary>
/// <param name="Outcome">結果の種類．</param>
/// <param name="Rejection">当てなかった理由．保存したとき，保存できなかったときは <see cref="EditRejection.None"/>．</param>
public sealed record UpdateResult(SaveOutcome Outcome, EditRejection Rejection);

/// <summary>
/// 記録の設定を読み書きする入口．同期の処理で，ほかの接続が書き込み中だと，約 5 秒戻らないことがある．
/// フォルダやファイルがあるかも確かめるので，UI のスレッドから呼ばない（別のスレッドで呼ぶ．代役に差し替えるときも同じ）．
/// </summary>
public interface IRecorderSettingsStore
{
    /// <summary>読む．読み取り専用で開く（ファイルもフォルダも作らない）．読めなかったときは，例外ではなく結果として返す．</summary>
    RecorderSettingsRead Read();

    /// <summary>
    /// 開いて，1 回の書き込みで，いまの設定を読み，変更を当てて，保存する．
    /// データベースがまだないときは，当たる変更のときだけ作る（当たらない変更では，ファイルもフォルダも作らない）．
    /// 画面が前に読んだ内容へではなく，保存するときに読んだ内容へ，変更を当てる．
    /// 開けない・書けないなどで保存できなかったときは，例外ではなく結果として返す．
    /// 変更を当てる関数が例外を投げたときは，何も保存せずに，その例外をそのまま外へ出す（保存できなかった結果にはしない．プログラムの誤りを隠さないため）．
    /// </summary>
    /// <param name="edit">
    /// いまの設定を受け取り，変更を当てた結果を返す関数．書き込みを握ったまま呼ばれるので，軽い処理だけにする．
    /// データベースがまだないときは，2 回呼ばれることがある（1 回目は，既定の設定に当ててみるだけ）ので，入力と結果だけで決まる処理にする．
    /// </param>
    UpdateResult TryUpdate(Func<RecorderSettings, EditResult> edit);
}
