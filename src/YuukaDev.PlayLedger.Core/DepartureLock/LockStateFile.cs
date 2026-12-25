using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>状態のファイルを読んだ結果．</summary>
public abstract record LockStateRead
{
    /// <summary>読めた．</summary>
    public sealed record Loaded(LockState State) : LockStateRead;

    /// <summary>ファイルがない．</summary>
    public sealed record Missing : LockStateRead;

    /// <summary>空，途中で切れている，版が違う，形が違う，開けない．</summary>
    public sealed record Broken(string Reason) : LockStateRead;
}

/// <summary>止める役の状態を，ファイルに保存する．</summary>
/// <param name="path">状態のファイル．</param>
/// <param name="readAttempts">開けない・読めないときに，読む回数の上限．</param>
/// <param name="retryDelay">読み直すまでの待ち．省けば 100 ミリ秒．</param>
/// <param name="writeAttempts">保存の置き換えが拒まれたときに，置き換える回数の上限．</param>
/// <param name="writeRetryDelay">置き換え直すまでの待ち．省けば 20 ミリ秒（止める役の 1 周期を，長く止めないため）．</param>
public sealed class LockStateFile(
    string path, int readAttempts = 10, TimeSpan? retryDelay = null, int writeAttempts = 5, TimeSpan? writeRetryDelay = null)
{
    /// <summary>ファイルの形の版．</summary>
    public const int Version = 1;

    /// <summary>取り込んだ依頼の ID は，新しいほうから，この件数だけを書く．</summary>
    private const int MaxHandledRequests = 32;

    private static readonly JsonSerializerOptions Options = new()
    {
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Converters =
        {
            new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false),
            new UtcConverter(),
            new SettingsConverter(),
        },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RequireEveryProperty } },
    };

    private readonly TimeSpan _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(100);
    private readonly TimeSpan _writeRetryDelay = writeRetryDelay ?? TimeSpan.FromMilliseconds(20);

    /// <summary>最後の保存が false のときの理由（例外の型の名前とメッセージ）．成功していれば null．</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// 状態を読む．例外は投げない．開けない・読めないときは，少し待って読み直してから「読めない」とする．
    /// 設定の写し（<see cref="LockState.LastGoodSettings"/>）だけが読めない形のときは，写しを null にして，ほかは読む．
    /// </summary>
    public LockStateRead Load()
    {
        string text;
        try
        {
            text = ReadWithRetry();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new LockStateRead.Missing();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // いま開けないだけでも「ない」とはしない．台帳が空だとして始めると，止めたプロセスを忘れるため．
            return new LockStateRead.Broken($"状態のファイルを開けません: {e.Message}");
        }

        try
        {
            if (JsonSerializer.Deserialize<StoredState>(text, Options) is not { } stored)
            {
                return new LockStateRead.Broken("中身が null です．");
            }

            if (stored.Version != Version)
            {
                return new LockStateRead.Broken($"版が違います: {stored.Version}");
            }

            var state = stored.ToState();
            return HasNullElement(state)
                ? new LockStateRead.Broken("一覧の中に null があります．")
                : new LockStateRead.Loaded(state);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException
            or FormatException or ArgumentException)
        {
            return new LockStateRead.Broken($"状態を読めません: {e.Message}");
        }
    }

    /// <summary>
    /// 同じフォルダの一時ファイル（&lt;名前&gt;.tmp）に書き切ってから，置き換える．書けなければ false（例外は投げない）．
    /// </summary>
    public bool TrySave(LockState state)
    {
        var stored = StoredState.From(state with { HandledRequests = [.. state.HandledRequests.TakeLast(MaxHandledRequests)] });
        var saved = AtomicFile.TryReplace(
            path, stream => JsonSerializer.Serialize(stream, stored, Options), writeAttempts, _writeRetryDelay, out var error);
        LastError = error;
        return saved;
    }

    // ほかのソフトが一瞬つかんでいるだけのことがあるので，開けない・読めないときは，少し待って読み直す．
    // 「読めない」を受けた側は空の状態を保存するので，すぐに諦めると，台帳と確定した回を失う．
    private string ReadWithRetry()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return AtomicFile.ReadText(path);
            }
            catch (Exception e) when (attempt < readAttempts && MayBeReadableLater(e))
            {
                Thread.Sleep(_retryDelay);
            }
        }
    }

    // ファイルやフォルダがないときは，待っても現れないので，読み直さない．
    private static bool MayBeReadableLater(Exception e) =>
        e is UnauthorizedAccessException or (IOException and not (FileNotFoundException or DirectoryNotFoundException));

    /// <summary>
    /// 項目が欠けたファイルを，既定値で埋めて読まないようにする（台帳を読み違えないため）．
    /// get だけのプロパティ（計算した値）は，読むときに入れる先がないので必須にしない（必須にすると，保存もできなくなる）．
    /// </summary>
    private static void RequireEveryProperty(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        foreach (var property in type.Properties)
        {
            property.IsRequired = property.Set is not null;
        }
    }

    // 一覧の要素の null は，型の指定では防げないので，ここで調べる．
    private static bool HasNullElement(LockState state) =>
        state.Rounds.Any(round => round is null
            || round.EmulatorDecisions.Any(decision => decision is null)
            || round.HandsOff.Any(group => group is null)
            || round.NoticesShown.Any(notice => notice is null))
        || state.Ledger.Any(entry => entry is null)
        || state.ResumeChecks.Any(check => check is null)
        || state.HandledRequests.Any(id => id is null);

    /// <summary>ファイルの形．版と，状態の項目を並べる．</summary>
    private sealed record StoredState(
        int Version,
        IReadOnlyList<ConfirmedRound> Rounds,
        IReadOnlyList<LedgerEntry> Ledger,
        bool LedgerUnreadable,
        LockSettings? LastGoodSettings,
        UntouchedSet LastGoodUntouched,
        IReadOnlyList<ResumeCheck> ResumeChecks,
        IReadOnlyList<string> HandledRequests,
        DateTimeOffset HeartbeatUtc)
    {
        public static StoredState From(LockState state) => new(
            LockStateFile.Version,
            state.Rounds,
            state.Ledger,
            state.LedgerUnreadable,
            state.LastGoodSettings,
            state.LastGoodUntouched,
            state.ResumeChecks,
            state.HandledRequests,
            state.HeartbeatUtc);

        public LockState ToState() => new(
            Rounds, Ledger, LedgerUnreadable, LastGoodSettings, LastGoodUntouched, ResumeChecks, HandledRequests, HeartbeatUtc);
    }

    /// <summary>時刻は UTC で書き，読むときも UTC にそろえる．</summary>
    private sealed class UtcConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetDateTimeOffset().ToUniversalTime();

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToUniversalTime());
    }

    /// <summary>設定の写しは，設定の表と同じ形にする．読めない形なら写しだけを捨てる（台帳と回のほうが大事）．</summary>
    private sealed class SettingsConverter : JsonConverter<LockSettings>
    {
        public override LockSettings? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return (LockSettingsJson.Parse(document.RootElement.GetRawText()) as LockSettingsRead.Loaded)?.Settings;
        }

        public override void Write(Utf8JsonWriter writer, LockSettings value, JsonSerializerOptions options) =>
            writer.WriteRawValue(LockSettingsJson.Serialize(value));
    }
}
