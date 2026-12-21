using System.Globalization;
using System.Text.Json;
using YuukaDev.PlayLedger.Core.Settings;

namespace YuukaDev.PlayLedger.Core.Storage;

/// <summary>
/// 設定の読み書き．<c>settings</c> 表に「キー: 値」で保存する．
/// 記録係は <see cref="GetRevision"/> の値が変わったときだけ設定を読み直す．
/// </summary>
public sealed class SettingsRepository(PlayLedgerDatabase db)
{
    private const string RecorderKey = "recorder";
    private const string RevisionKey = "revision";
    private const string LanguageKey = "ui.language";
    private const string DefaultLanguage = "ja";

    /// <summary>
    /// 手で書いた JSON を読むときの決まり．コメントと末尾のカンマを許し，項目名の大文字小文字を区別しない．
    /// 知らない項目名はエラーにする（打ち間違いを黙って無視すると，その項目が既定値に戻ってしまうため）．
    /// </summary>
    private static readonly JsonSerializerOptions ImportOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>記録の設定を読む．保存されていない・壊れているときは既定値を返す．</summary>
    public RecorderSettings LoadRecorderSettings()
    {
        if (Get(RecorderKey) is not { } json)
        {
            return RecorderSettings.Default;
        }

        try
        {
            return Normalize(JsonSerializer.Deserialize<StoredRecorderSettings>(json));
        }
        catch (JsonException)
        {
            return RecorderSettings.Default;
        }
    }

    /// <summary>記録の設定を保存し，版の番号を 1 つ進める．</summary>
    public void SaveRecorderSettings(RecorderSettings settings, DateTimeOffset nowUtc)
    {
        using var transaction = db.BeginWrite();
        Set(RecorderKey, JsonSerializer.Serialize(settings), nowUtc);
        Set(RevisionKey, (GetRevision() + 1).ToString(CultureInfo.InvariantCulture), nowUtc);
        transaction.Commit();
    }

    /// <summary>
    /// JSON で書いた記録の設定を取り込んで保存する．書いていない項目は既定値になる．
    /// 設定の画面ができるまでの入れ方として使う．
    /// </summary>
    /// <returns>保存した設定．</returns>
    /// <exception cref="FormatException">JSON として読めない．この場合，いまの設定は変えない．</exception>
    public RecorderSettings ImportRecorderSettings(string json, DateTimeOffset nowUtc)
    {
        StoredRecorderSettings? stored;
        try
        {
            stored = JsonSerializer.Deserialize<StoredRecorderSettings>(json, ImportOptions);
        }
        catch (JsonException e)
        {
            throw new FormatException($"設定の JSON を読めません: {e.Message}", e);
        }

        if (stored is null)
        {
            throw new FormatException("設定の JSON が空です．");
        }

        var settings = Normalize(stored);
        SaveRecorderSettings(settings, nowUtc);
        return settings;
    }

    /// <summary>設定の版の番号．保存するたびに 1 つ進む．</summary>
    public long GetRevision() =>
        long.TryParse(Get(RevisionKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var revision) ? revision : 0;

    /// <summary>表示言語の ID．設定していなければ日本語．</summary>
    public string GetLanguage() => Get(LanguageKey) ?? DefaultLanguage;

    /// <summary>表示言語の ID を保存する．</summary>
    public void SetLanguage(string languageId, DateTimeOffset nowUtc) => Set(LanguageKey, languageId, nowUtc);

    private static RecorderSettings Normalize(StoredRecorderSettings? stored)
    {
        var d = RecorderSettings.Default;
        if (stored is null)
        {
            return d;
        }

        // 手で書いた JSON に null や空が混ざっていても，使える項目だけ残す．
        // 1 か所の書き損じで，記録全体を止めないため．
        return new RecorderSettings(
            NonBlank(stored.WatchFolders) ?? d.WatchFolders,
            NonBlank(stored.ExcludedFolders) ?? d.ExcludedFolders,
            NonBlank(stored.ExcludedExePatterns) ?? d.ExcludedExePatterns,
            stored.Emulators?
                .Where(e => !string.IsNullOrWhiteSpace(e?.ExePath) && !string.IsNullOrWhiteSpace(e.KindId))
                .Select(e => new EmulatorRegistration(e!.ExePath!, e.KindId!))
                .ToList() ?? d.Emulators,
            stored.CustomEmulatorKinds?
                .Where(k => !string.IsNullOrWhiteSpace(k?.Id) && !string.IsNullOrWhiteSpace(k.TitlePattern))
                .Select(k =>
                {
                    var name = string.IsNullOrWhiteSpace(k!.DisplayName) ? k.Id! : k.DisplayName;
                    return new EmulatorKind(k.Id!, name, string.IsNullOrWhiteSpace(k.Platform) ? name : k.Platform, k.TitlePattern!);
                })
                .ToList() ?? d.CustomEmulatorKinds);
    }

    private static List<string>? NonBlank(List<string?>? values) =>
        values?.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).ToList();

    private string? Get(string key)
    {
        using var command = db.Command("SELECT value FROM settings WHERE key = $key", ("$key", key));
        return command.ExecuteScalar() as string;
    }

    private void Set(string key, string value, DateTimeOffset nowUtc) =>
        db.Execute(
            """
            INSERT INTO settings(key, value, updated_utc_ms) VALUES($key, $value, $now)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_utc_ms = excluded.updated_utc_ms
            """,
            ("$key", key), ("$value", value), ("$now", nowUtc.ToMs()));

    /// <summary>保存してある JSON の形．項目が欠けていても読めるよう，すべて null を許す．</summary>
    private sealed record StoredRecorderSettings(
        List<string?>? WatchFolders,
        List<string?>? ExcludedFolders,
        List<string?>? ExcludedExePatterns,
        List<StoredRegistration?>? Emulators,
        List<StoredKind?>? CustomEmulatorKinds);

    private sealed record StoredRegistration(string? ExePath, string? KindId);

    private sealed record StoredKind(string? Id, string? DisplayName, string? Platform, string? TitlePattern);
}
