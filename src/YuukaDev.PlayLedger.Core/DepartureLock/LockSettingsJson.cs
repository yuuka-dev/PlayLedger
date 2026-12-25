using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>出発ロックの設定の，JSON の形と検証．</summary>
public static class LockSettingsJson
{
    /// <summary>保存の形の版．</summary>
    public const int Version = 1;

    private const string TimeFormat = "HH:mm";
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>記録の設定の取り込みと同じ読み方（コメントと末尾のカンマを許し，項目名の大文字小文字を区別しない．知らない項目と，同じ項目の重なりはエラー）．</summary>
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    /// <summary>保存する文字列にする．曜日は曜日の順，上書きは日付の順に並べる．AI 用のゲームは，入っている順のまま（並べ替えない）．</summary>
    public static string Serialize(LockSettings settings)
    {
        var weekly = new OrderedDictionary<string, string?>();
        foreach (var (day, time) in settings.Weekly.OrderBy(pair => pair.Key))
        {
            weekly.Add(day.ToString(), Format(time));
        }

        return JsonSerializer.Serialize(new StoredSettings(
            Version,
            settings.TimeZoneId,
            weekly,
            [.. settings.Overrides
                .OrderBy(o => o.Date)
                .Select(o => new StoredOverride(
                    o.Date.ToString(DateFormat, CultureInfo.InvariantCulture),
                    o.Departure is { } departure ? Format(departure) : null))],
            settings.LockMinutes,
            settings.CutoffMinutes,
            [.. settings.AiGames.Select(key => new StoredGameKey(key.Kind.ToString(), key.Value))]));
    }

    /// <summary>保存された文字列を読む．null は，まだ保存されていない（Missing）．例外は投げない．</summary>
    public static LockSettingsRead Parse(string? json)
    {
        if (json is null)
        {
            return new LockSettingsRead.Missing();
        }

        StoredSettings? stored;
        try
        {
            stored = JsonSerializer.Deserialize<StoredSettings>(json, ReadOptions);
        }
        catch (JsonException e)
        {
            return new LockSettingsRead.Broken($"JSON を読めません: {e.Message}");
        }

        if (stored is null)
        {
            return new LockSettingsRead.Broken("JSON が空です．");
        }

        if (stored.Version != Version)
        {
            return new LockSettingsRead.Broken($"版が違います: {stored.Version}");
        }

        try
        {
            var settings = ToSettings(stored);
            var problems = Validate(settings);
            return problems.Count == 0
                ? new LockSettingsRead.Loaded(settings)
                : new LockSettingsRead.Broken(string.Join(" / ", problems));
        }
        catch (FormatException e)
        {
            return new LockSettingsRead.Broken(e.Message);
        }
    }

    /// <summary>問題の説明（ログ用の短い文）を返す．空なら正しい．</summary>
    public static IReadOnlyList<string> Validate(LockSettings settings)
    {
        var problems = new List<string>();
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(settings.TimeZoneId, out _))
        {
            problems.Add($"タイムゾーンが見つかりません: {settings.TimeZoneId}");
        }

        if (settings.LockMinutes is < LockDefaults.MinLockMinutes or > LockDefaults.MaxLockMinutes)
        {
            problems.Add($"ロックの長さが範囲の外です: {settings.LockMinutes} 分");
        }

        if (settings.CutoffMinutes is < LockDefaults.MinCutoffMinutes or > LockDefaults.MaxCutoffMinutes)
        {
            problems.Add($"締め切りが範囲の外です: {settings.CutoffMinutes} 分");
        }

        if (settings.Weekly.Keys.Any(day => !Enum.IsDefined(day)))
        {
            problems.Add("知らない曜日があります．");
        }

        if (settings.Overrides.Select(o => o.Date).Distinct().Count() != settings.Overrides.Count)
        {
            problems.Add("上書きの日付が重なっています．");
        }

        if (settings.AiGames.Any(key => !Enum.IsDefined(key.Kind)))
        {
            problems.Add("AI 用の印に，知らない種別があります．");
        }

        if (settings.AiGames.Any(key => string.IsNullOrWhiteSpace(key.Value)))
        {
            problems.Add("AI 用の印に，空の値があります．");
        }

        if (settings.AiGames.Distinct(GameKeyComparer.Instance).Count() != settings.AiGames.Count)
        {
            problems.Add("AI 用の印が重なっています．");
        }

        return problems;
    }

    /// <summary>読んだままの形から，設定を作る．</summary>
    /// <exception cref="FormatException">使えない値がある．</exception>
    private static LockSettings ToSettings(StoredSettings stored)
    {
        if (string.IsNullOrWhiteSpace(stored.TimeZoneId))
        {
            throw new FormatException("TimeZoneId がありません．");
        }

        var weekly = new Dictionary<DayOfWeek, TimeOnly>();
        var days = new HashSet<DayOfWeek>();
        foreach (var (name, time) in stored.Weekly ?? new Dictionary<string, string?>())
        {
            var day = ParseName<DayOfWeek>(name, "曜日");
            if (!days.Add(day))
            {
                throw new FormatException($"曜日が重なっています: {name}");
            }

            // null は「なし」
            if (time is not null)
            {
                weekly.Add(day, ParseTime(time));
            }
        }

        var overrides = new List<DateOverride>();
        foreach (var entry in stored.Overrides ?? [])
        {
            if (entry is null
                || !DateOnly.TryParseExact(entry.Date, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                throw new FormatException($"上書きの日付を読めません: {entry?.Date}");
            }

            overrides.Add(new DateOverride(date, entry.Departure is null ? null : ParseTime(entry.Departure)));
        }

        var aiGames = new List<GameKey>();
        foreach (var entry in stored.AiGames ?? [])
        {
            if (entry is null)
            {
                throw new FormatException("AI 用の印に null があります．");
            }

            aiGames.Add(new GameKey(ParseName<GameKind>(entry.Kind, "種別"), entry.Value ?? string.Empty));
        }

        return new LockSettings(
            stored.TimeZoneId,
            weekly,
            overrides,
            stored.LockMinutes ?? LockDefaults.LockMinutes,
            stored.CutoffMinutes ?? LockDefaults.CutoffMinutes,
            aiGames);
    }

    private static string Format(TimeOnly time) => time.ToString(TimeFormat, CultureInfo.InvariantCulture);

    // TryParseExact は "24:00" も受け付けて 0:00 にするので，書き直して同じ文字列になるものだけを使う．
    private static TimeOnly ParseTime(string text) =>
        TimeOnly.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) && Format(time) == text
            ? time
            : throw new FormatException($"時刻を読めません: {text}");

    /// <summary>名前（大文字小文字は区別しない）を，列挙の値にする．番号で書いたものは受け付けない．</summary>
    private static TEnum ParseName<TEnum>(string? name, string what)
        where TEnum : struct, Enum
    {
        foreach (var value in Enum.GetValues<TEnum>())
        {
            if (string.Equals(value.ToString(), name, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        throw new FormatException($"{what}を読めません: {name}");
    }

    /// <summary>保存してある JSON の形．項目が欠けていても読めるよう，すべて null を許す．</summary>
    private sealed record StoredSettings(
        int? Version,
        string? TimeZoneId,
        IDictionary<string, string?>? Weekly,
        List<StoredOverride?>? Overrides,
        int? LockMinutes,
        int? CutoffMinutes,
        List<StoredGameKey?>? AiGames);

    /// <summary>Departure は，休みなら null と書く（書き忘れを休みにしないため，項目そのものは必ず要る）．</summary>
    private sealed record StoredOverride(string? Date, [property: JsonRequired] string? Departure);

    private sealed record StoredGameKey(string? Kind, string? Value);
}
