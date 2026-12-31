using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>出発ロックの設定の，JSON の形と検証．</summary>
public static class LockSettingsJson
{
    /// <summary>保存の形の版．書くのはこの版だけで，版 1 も読める．</summary>
    public const int Version = 2;

    /// <summary>宣言の項目（既定の出発の時刻，選んだゲームとエミュレータ）がない，前の版．</summary>
    private const int Version1 = 1;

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

    /// <summary>
    /// 保存する文字列にする．曜日は曜日の順，上書きは日付の順に並べる．
    /// AI 用のゲームと，宣言で止めるゲーム・エミュレータは，入っている順のまま（並べ替えない）．
    /// </summary>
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
            [.. settings.AiGames.Select(ToStored)],
            settings.DefaultDeparture is { } defaultDeparture ? Format(defaultDeparture) : null,
            [.. settings.DeclaredGames.Select(ToStored)],
            [.. settings.DeclaredEmulators]));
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

        if (stored.Version is not (Version or Version1))
        {
            return new LockSettingsRead.Broken($"版が違います: {stored.Version}");
        }

        if (stored.Version == Version1)
        {
            // 版 1 の形でも読み直して，版 2 で足した項目があれば，知らない項目として断る（null を書いたものも）．
            try
            {
                JsonSerializer.Deserialize<StoredSettingsV1>(json, ReadOptions);
            }
            catch (JsonException e)
            {
                return new LockSettingsRead.Broken($"版 {Version1} にない項目があります: {e.Message}");
            }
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

        // エミュレータは exe の場所で選ぶので，ここには入らない．
        if (settings.DeclaredGames.Any(key => key.Kind is not (GameKind.Steam or GameKind.Folder)))
        {
            problems.Add("宣言で止めるゲームに，使えない種別があります．");
        }

        if (settings.DeclaredGames.Any(key => string.IsNullOrWhiteSpace(key.Value)))
        {
            problems.Add("宣言で止めるゲームに，空の値があります．");
        }

        if (settings.DeclaredGames.Distinct(GameKeyComparer.Instance).Count() != settings.DeclaredGames.Count)
        {
            problems.Add("宣言で止めるゲームが重なっています．");
        }

        if (settings.DeclaredGames.Intersect(settings.AiGames, GameKeyComparer.Instance).Any())
        {
            problems.Add("AI 用の印があるゲームが，宣言で止めるゲームにあります．");
        }

        if (settings.DeclaredEmulators.Any(path => !Path.IsPathFullyQualified(path)))
        {
            problems.Add("宣言で止めるエミュレータに，絶対パスでないものがあります．");
        }

        if (settings.DeclaredEmulators.Distinct(StringComparer.OrdinalIgnoreCase).Count() != settings.DeclaredEmulators.Count)
        {
            problems.Add("宣言で止めるエミュレータが重なっています．");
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

        var aiGames = ToKeys(stored.AiGames, "AI 用の印");
        var declaredGames = ToKeys(stored.DeclaredGames, "宣言で止めるゲーム");

        var declaredEmulators = new List<string>();
        foreach (var path in stored.DeclaredEmulators ?? [])
        {
            declaredEmulators.Add(path ?? throw new FormatException("宣言で止めるエミュレータに null があります．"));
        }

        return new LockSettings(
            stored.TimeZoneId,
            weekly,
            overrides,
            stored.LockMinutes ?? LockDefaults.LockMinutes,
            stored.CutoffMinutes ?? LockDefaults.CutoffMinutes,
            aiGames,
            stored.DefaultDeparture is null ? null : ParseTime(stored.DefaultDeparture),
            declaredGames,
            declaredEmulators);
    }

    /// <exception cref="FormatException">null か，読めない種別がある．</exception>
    private static List<GameKey> ToKeys(List<StoredGameKey?>? entries, string what)
    {
        var keys = new List<GameKey>();
        foreach (var entry in entries ?? [])
        {
            if (entry is null)
            {
                throw new FormatException($"{what}に null があります．");
            }

            keys.Add(new GameKey(ParseName<GameKind>(entry.Kind, "種別"), entry.Value ?? string.Empty));
        }

        return keys;
    }

    private static StoredGameKey ToStored(GameKey key) => new(key.Kind.ToString(), key.Value);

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
        List<StoredGameKey?>? AiGames,
        string? DefaultDeparture,
        List<StoredGameKey?>? DeclaredGames,
        List<string?>? DeclaredEmulators);

    /// <summary>版 1 の JSON の形．版 2 で足した項目がないことを確かめるためだけに使う．</summary>
    private sealed record StoredSettingsV1(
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
