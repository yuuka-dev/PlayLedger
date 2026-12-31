using System.Text.Json;
using System.Text.Json.Serialization;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>止める役への依頼の種類．</summary>
public enum LockRequestKind
{
    /// <summary>いまの回を外す（非常口）．</summary>
    Release,

    /// <summary>止める役を終わらせる．</summary>
    Quit,

    /// <summary>宣言（「今日は出発する」）．宣言のファイルにだけ置く．</summary>
    Declare,
}

/// <summary>止める役への依頼．</summary>
/// <param name="Id">依頼の ID（同じ依頼を二度取り込まない）．</param>
/// <param name="Kind">種類．</param>
/// <param name="CreatedUtc">作った時刻．</param>
/// <param name="DepartureUtc">出発の時刻．宣言だけが持つ．</param>
public sealed record LockRequest(
    string Id, LockRequestKind Kind, DateTimeOffset CreatedUtc, DateTimeOffset? DepartureUtc = null);

/// <summary>止める役への依頼を置くファイル（宣言のファイルも，場所が違うだけで同じ形）．</summary>
/// <param name="path">依頼のファイル．</param>
/// <param name="writeAttempts">置き換えが拒まれたときに，置き換える回数の上限．</param>
/// <param name="writeRetryDelay">置き換え直すまでの待ち．省けば 20 ミリ秒．</param>
public sealed class LockRequestFile(string path, int writeAttempts = 5, TimeSpan? writeRetryDelay = null)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) },
    };

    private readonly TimeSpan _writeRetryDelay = writeRetryDelay ?? TimeSpan.FromMilliseconds(20);

    /// <summary>最後の書き込みが false のときの理由（例外の型の名前とメッセージ）．成功していれば null．</summary>
    public string? LastError { get; private set; }

    /// <summary>ファイルがあるか（<see cref="TryRead"/> が null のとき，「ない」と「いま開けない」を分ける）．</summary>
    public bool Exists => File.Exists(path);

    /// <summary>依頼を読む．ないときは null．読めない・形が違うものは，消して null．例外は投げない．</summary>
    public LockRequest? TryRead()
    {
        string text;
        try
        {
            text = AtomicFile.ReadText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // ない，または，いま開けない．開けないだけのものは消さずに，次の周期でまた読む．
            return null;
        }

        if (Parse(text) is { } request)
        {
            return request;
        }

        TryDelete();
        return null;
    }

    /// <summary>依頼を置く（一時ファイルに書いてから改名する）．書けなければ false（理由は <see cref="LastError"/>）．</summary>
    public bool TryWrite(LockRequest request)
    {
        var written = AtomicFile.TryReplace(
            path,
            stream => JsonSerializer.Serialize(
                stream,
                request with
                {
                    CreatedUtc = request.CreatedUtc.ToUniversalTime(),
                    DepartureUtc = request.DepartureUtc?.ToUniversalTime(),
                },
                Options),
            writeAttempts,
            _writeRetryDelay,
            out var error);
        LastError = error;
        return written;
    }

    /// <summary>依頼のファイルを消す．消せたら，または，もともとなければ true．</summary>
    public bool TryDelete()
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static LockRequest? Parse(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<LockRequest>(text, Options) is { Id.Length: > 0 } request ? request : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
