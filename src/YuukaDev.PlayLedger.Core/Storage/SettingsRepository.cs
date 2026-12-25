using System.Globalization;
using System.Text.Json;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Settings;

namespace YuukaDev.PlayLedger.Core.Storage;

/// <summary>
/// 設定の読み書き．<c>settings</c> 表に「キー: 値」で保存する．
/// 記録係は <see cref="GetRevision"/> の値が変わったときだけ設定を読み直す．
/// </summary>
public sealed class SettingsRepository(PlayLedgerDatabase db)
{
    private const string RecorderKey = "recorder";
    private const string LockKey = "lock";
    private const string RevisionKey = "revision";
    private const string LanguageKey = "ui.language";
    private const string ThemeKey = "ui.theme";
    private const string DefaultLanguage = "ja";

    /// <summary>
    /// 手で書いた JSON を読むときの決まり．コメントと末尾のカンマを許し，項目名の大文字小文字を区別しない．
    /// 知らない項目名はエラーにする（打ち間違いを黙って無視すると，その項目が既定値に戻ってしまうため）．
    /// 同じ項目名を 2 回書いた場合もエラーにする（後ろに書いたほうだけが残り，前に書いたほうが黙って捨てられるため）．
    /// </summary>
    private static readonly JsonSerializerOptions ImportOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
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
        BumpRevision(nowUtc);
        transaction.Commit();
    }

    /// <summary>
    /// 記録の設定を，1 回の書き込みの中で，読んで，変えて，保存する（版の番号を 1 つ進める）．
    /// 変える関数には，いま保存されている設定を渡す（ほかの接続が，直前に保存した変更も入っている）．
    /// 関数が null を返したら，保存しない（版も進めない）．
    /// 関数が例外を投げたら，何も保存せずに，その例外をそのまま外へ出す．
    /// <para>
    /// 変える関数は，書き込みロックを持ったまま呼ばれる．記録係の書き込みを待たせるので，軽い処理だけにする
    /// （フォルダがあるかの確認などは，呼ぶ前に済ませる）．
    /// </para>
    /// </summary>
    /// <param name="change">いま保存されている設定を受け取り，変えた設定を返す．変えないときは null を返す．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    /// <returns>保存したら true．</returns>
    public bool UpdateRecorderSettings(Func<RecorderSettings, RecorderSettings?> change, DateTimeOffset nowUtc)
    {
        // 書き込みロックを取ってから読む．読んだあとに，ほかの接続が保存した変更を，古い内容で上書きしないため．
        // SaveRecorderSettings は自分でまとまりを始めるので，ここからは呼ばず，同じまとまりの中で保存と版の更新を行う．
        using var transaction = db.BeginWrite();
        if (change(LoadRecorderSettings()) is not { } changed)
        {
            // 確定せずに抜ける．まとまりは捨てられ，何も書かれない．
            return false;
        }

        Set(RecorderKey, JsonSerializer.Serialize(changed), nowUtc);
        BumpRevision(nowUtc);
        transaction.Commit();
        return true;
    }

    /// <summary>
    /// JSON で書いた記録の設定を取り込んで保存する．書いていない項目は既定値になる．
    /// 画面にない設定（自作のエミュレータの種類）を入れる道として使う．
    /// </summary>
    /// <returns>保存した設定と，書きかけで読み飛ばした項目．</returns>
    /// <exception cref="FormatException">JSON として読めない．この場合，いまの設定は変えない．</exception>
    public RecorderSettingsImport ImportRecorderSettings(string json, DateTimeOffset nowUtc)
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

        var skipped = new List<SettingsWarning>();
        var settings = Normalize(stored, skipped);
        SaveRecorderSettings(settings, nowUtc);
        return new RecorderSettingsImport(settings, skipped);
    }

    /// <summary>出発ロックの設定を読む．まだ保存していなければ Missing，読めなければ Broken．</summary>
    public LockSettingsRead LoadLockSettings() => LockSettingsJson.Parse(Get(LockKey));

    /// <summary>
    /// 出発ロックの設定を，1 回の書き込みの中で，読んで，変えて，保存する（版の番号を 1 つ進める）．
    /// 変える関数には，いま保存されている設定を渡す．保存していない・読めないときは null を渡す．
    /// 関数が null を返したら，保存しない（版も進めない）．
    /// 関数が例外を投げたら，何も保存せずに，その例外をそのまま外へ出す．
    /// <para>
    /// 変える関数は，書き込みロックを持ったまま呼ばれる．記録係の書き込みを待たせるので，軽い処理だけにする．
    /// </para>
    /// </summary>
    /// <param name="change">いま保存されている設定（ないときは null）を受け取り，変えた設定を返す．変えないときは null を返す．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    /// <returns>保存したら true．</returns>
    /// <exception cref="ArgumentException">返された設定が正しくない．何も保存しない．</exception>
    public bool UpdateLockSettings(Func<LockSettings?, LockSettings?> change, DateTimeOffset nowUtc)
    {
        // UpdateRecorderSettings と同じく，書き込みロックを取ってから読む．
        using var transaction = db.BeginWrite();
        var current = (LoadLockSettings() as LockSettingsRead.Loaded)?.Settings;
        if (change(current) is not { } changed)
        {
            return false;
        }

        if (LockSettingsJson.Validate(changed) is { Count: > 0 } problems)
        {
            throw new ArgumentException($"出発ロックの設定が正しくありません: {string.Join(" / ", problems)}", nameof(change));
        }

        Set(LockKey, LockSettingsJson.Serialize(changed), nowUtc);
        BumpRevision(nowUtc);
        transaction.Commit();
        return true;
    }

    /// <summary>JSON で書いた出発ロックの設定を取り込んで保存する（版の番号を 1 つ進める）．</summary>
    /// <exception cref="FormatException">読めない，または正しくない．この場合，いまの設定は変えない．</exception>
    public void ImportLockSettings(string json, DateTimeOffset nowUtc)
    {
        var read = LockSettingsJson.Parse(json);
        if (read is not LockSettingsRead.Loaded loaded)
        {
            var reason = read is LockSettingsRead.Broken broken ? broken.Reason : "JSON がありません．";
            throw new FormatException($"出発ロックの設定を読めません: {reason}");
        }

        UpdateLockSettings(_ => loaded.Settings, nowUtc);
    }

    /// <summary>
    /// 設定の版の番号．記録の設定，出発ロックの設定，表示言語を保存するたびに 1 つ進む（テーマを保存しても進まない）．
    /// </summary>
    public long GetRevision() =>
        long.TryParse(Get(RevisionKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var revision) ? revision : 0;

    /// <summary>表示言語の ID．設定していなければ日本語．</summary>
    public string GetLanguage() => Get(LanguageKey) ?? DefaultLanguage;

    /// <summary>表示言語の ID を保存し，設定の版の番号を 1 つ進める（記録係が，言語を読み直す合図になる）．</summary>
    public void SetLanguage(string languageId, DateTimeOffset nowUtc)
    {
        using var transaction = db.BeginWrite();
        Set(LanguageKey, languageId, nowUtc);
        BumpRevision(nowUtc);
        transaction.Commit();
    }

    /// <summary>テーマの ID．設定していなければ null．</summary>
    public string? GetTheme() => Get(ThemeKey);

    /// <summary>テーマの ID を保存する．設定の版の番号は進めない（テーマは，記録係に関わらない）．</summary>
    public void SetTheme(string themeId, DateTimeOffset nowUtc) => Set(ThemeKey, themeId, nowUtc);

    /// <param name="stored">読んだままの設定．</param>
    /// <param name="skipped">書きかけで読み飛ばした項目を足す先．要らなければ null．</param>
    private static RecorderSettings Normalize(StoredRecorderSettings? stored, List<SettingsWarning>? skipped = null)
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
            stored.Emulators is { } emulators ? Complete(emulators, skipped) : d.Emulators,
            stored.CustomEmulatorKinds is { } kinds ? Complete(kinds, skipped) : d.CustomEmulatorKinds);
    }

    private static List<string>? NonBlank(List<string?>? values) =>
        values?.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).ToList();

    /// <summary>ExePath と KindId の両方を書いた登録だけを残す．</summary>
    private static List<EmulatorRegistration> Complete(List<StoredRegistration?> stored, List<SettingsWarning>? skipped)
    {
        var result = new List<EmulatorRegistration>();
        foreach (var entry in stored)
        {
            if (!string.IsNullOrWhiteSpace(entry?.ExePath) && !string.IsNullOrWhiteSpace(entry.KindId))
            {
                result.Add(new EmulatorRegistration(entry.ExePath, entry.KindId));
            }
            else if (FirstWritten(entry?.ExePath, entry?.KindId) is { } written)
            {
                // 片方だけ書いてある．何も書いていない項目は，伝える中身がないので数えない．
                skipped?.Add(new SettingsWarning(SettingsWarningKind.IncompleteEmulator, written));
            }
        }

        return result;
    }

    /// <summary>Id と TitlePattern の両方を書いた種類だけを残す．</summary>
    private static List<EmulatorKind> Complete(List<StoredKind?> stored, List<SettingsWarning>? skipped)
    {
        var result = new List<EmulatorKind>();
        foreach (var entry in stored)
        {
            if (!string.IsNullOrWhiteSpace(entry?.Id) && !string.IsNullOrWhiteSpace(entry.TitlePattern))
            {
                var name = string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.Id : entry.DisplayName;
                result.Add(new EmulatorKind(entry.Id, name, string.IsNullOrWhiteSpace(entry.Platform) ? name : entry.Platform, entry.TitlePattern));
            }
            else if (FirstWritten(entry?.Id, entry?.DisplayName, entry?.Platform, entry?.TitlePattern) is { } written)
            {
                skipped?.Add(new SettingsWarning(SettingsWarningKind.IncompleteEmulatorKind, written));
            }
        }

        return result;
    }

    /// <summary>書いてある（空でない）最初の値．どれも書いていなければ null．</summary>
    private static string? FirstWritten(params ReadOnlySpan<string?> values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>設定の版の番号を 1 つ進める．読んでから書くので，書き込みのトランザクションの中で呼ぶ．</summary>
    private void BumpRevision(DateTimeOffset nowUtc) =>
        Set(RevisionKey, (GetRevision() + 1).ToString(CultureInfo.InvariantCulture), nowUtc);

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
