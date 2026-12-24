namespace YuukaDev.PlayLedger.Core.Localization;

/// <summary>設定の言語と，いま使っている文言を比べる．</summary>
public static class LanguageSwitch
{
    /// <summary>
    /// 設定の言語が，いま使っている文言の言語と違えば，その言語の文言を返す．
    /// 同じとき（知らない値で，結局いまと同じ言語になるときを含む）と，まだ読めていないとき（null）は，null を返す．
    /// </summary>
    public static Localizer? Next(Localizer current, string? settingLanguageId)
    {
        if (settingLanguageId is null)
        {
            return null;
        }

        // 設定の値どうしでは比べない．知らない値は日本語になり，大文字小文字は読むときに正されるので，読んだあとの言語で比べる．
        var next = Localizer.Load(settingLanguageId);
        return next.LanguageId == current.LanguageId ? null : next;
    }
}
