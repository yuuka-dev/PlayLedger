namespace YuukaDev.PlayLedger.Core.Lifecycle;

/// <summary>1 回で終わるコマンド（設定を入れる，自動起動を登録する）の結果．</summary>
/// <param name="Detail">結果の詳細（件数，登録した場所など）．なければ空．</param>
/// <param name="Warnings">成功はしたが，利用者に伝えるべき注意．</param>
public sealed record CommandResult(string Detail, IReadOnlyList<string> Warnings)
{
    /// <summary>ダイアログに出す本文．注意があれば，見出しをつけて詳細の後ろに並べる．</summary>
    /// <param name="warningsHeading">注意の見出し．</param>
    public string ToMessage(string warningsHeading)
    {
        if (Warnings.Count == 0)
        {
            return Detail;
        }

        var warnings = $"{warningsHeading}\n{string.Join('\n', Warnings.Select(warning => $"- {warning}"))}";
        return Detail.Length == 0 ? warnings : $"{Detail}\n\n{warnings}";
    }
}
