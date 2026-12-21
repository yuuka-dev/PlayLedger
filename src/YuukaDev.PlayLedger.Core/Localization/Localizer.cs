using System.Text.Json;

namespace YuukaDev.PlayLedger.Core.Localization;

/// <summary>
/// 画面に出す文言を，選んだ言語で引く．
/// 文言は「キー: 文言」の JSON で，このアセンブリに埋め込んである．
/// </summary>
public sealed class Localizer
{
    private const string ResourcePrefix = "PlayLedger.Strings.";

    private readonly IReadOnlyDictionary<string, string> _strings;
    private readonly IReadOnlyDictionary<string, string> _fallback;

    private Localizer(string languageId, IReadOnlyDictionary<string, string> strings, IReadOnlyDictionary<string, string> fallback)
    {
        LanguageId = languageId;
        _strings = strings;
        _fallback = fallback;
    }

    /// <summary>この文言集の言語の ID．</summary>
    public string LanguageId { get; }

    /// <summary>
    /// キーに対する文言．その言語にない → 日本語 → それもなければキーそのもの．
    /// </summary>
    public string this[string key] =>
        _strings.TryGetValue(key, out var text) || _fallback.TryGetValue(key, out text) ? text : key;

    /// <summary>言語を読み込む．知らない ID は日本語にする．</summary>
    public static Localizer Load(string languageId)
    {
        var japanese = Read(Languages.Japanese) ?? new Dictionary<string, string>();
        var id = Languages.All.FirstOrDefault(known => string.Equals(known, languageId, StringComparison.OrdinalIgnoreCase));
        return id is null || id == Languages.Japanese || Read(id) is not { } strings
            ? new Localizer(Languages.Japanese, japanese, japanese)
            : new Localizer(id, strings, japanese);
    }

    private static Dictionary<string, string>? Read(string languageId)
    {
        using var stream = typeof(Localizer).Assembly.GetManifestResourceStream($"{ResourcePrefix}{languageId}.json");
        return stream is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
    }
}
