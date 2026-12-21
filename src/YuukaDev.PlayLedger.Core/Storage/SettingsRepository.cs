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
        using var transaction = db.Connection.BeginTransaction();
        Set(RecorderKey, JsonSerializer.Serialize(settings), nowUtc);
        Set(RevisionKey, (GetRevision() + 1).ToString(CultureInfo.InvariantCulture), nowUtc);
        transaction.Commit();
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
        return stored is null
            ? d
            : new RecorderSettings(
                stored.WatchFolders ?? d.WatchFolders,
                stored.ExcludedFolders ?? d.ExcludedFolders,
                stored.ExcludedExePatterns ?? d.ExcludedExePatterns,
                stored.Emulators ?? d.Emulators,
                stored.CustomEmulatorKinds ?? d.CustomEmulatorKinds);
    }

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
        List<string>? WatchFolders,
        List<string>? ExcludedFolders,
        List<string>? ExcludedExePatterns,
        List<EmulatorRegistration>? Emulators,
        List<EmulatorKind>? CustomEmulatorKinds);
}
