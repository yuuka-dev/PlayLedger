using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>読めなかったときの扱い．日，週・月，年間ハイライトの画面が，同じ決まりを使う．</summary>
internal static class LoadFailure
{
    /// <summary>前に読めた内容を残すか．読めなかった（Failed）で，同じものの内容を出しているときだけ，残す．</summary>
    /// <param name="kind">読んだ結果の種類．</param>
    /// <param name="isShowingSame">いま出している内容が，読もうとしたものと同じか．</param>
    public static bool KeepsShown(LoadKind kind, bool isShowingSame) => kind == LoadKind.Failed && isShowingSame;

    /// <summary>知らせの文言．<paramref name="kind"/> が Loaded なら例外．</summary>
    /// <param name="kind">読んだ結果の種類．</param>
    /// <param name="keepsShown">前に読めた内容を残すか（<see cref="KeepsShown"/>）．</param>
    /// <param name="text">画面に出す文言．</param>
    public static string MessageOf(LoadKind kind, bool keepsShown, Localizer text) => kind switch
    {
        // 文言のキーは日の画面のものだが，中身は画面を選ばないので，ほかの画面もそのまま使う．
        LoadKind.Failed when keepsShown => text["viewer.day.read_failed"],
        LoadKind.Failed => text["viewer.day.cannot_open"],
        LoadKind.NoDatabase => text["viewer.day.no_database"],
        LoadKind.VersionMismatch => text["viewer.day.version_mismatch"],
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "読めなかった結果ではありません．"),
    };
}
