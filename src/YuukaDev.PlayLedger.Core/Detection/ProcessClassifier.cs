using System.IO.Enumeration;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Steam;

namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>
/// exe の場所から，それを何として記録するかを決める．
/// 順番: 登録したエミュレータ → 除外 → Steam → 監視フォルダ → それ以外は記録しない．
/// </summary>
public sealed class ProcessClassifier
{
    private static readonly Classification IgnoredResult = new Classification.Ignored();

    private readonly RecorderSettings _settings;
    private readonly SteamLibraryIndex _steam;

    /// <summary>登録したエミュレータの exe（正規化したパス）→ 種類．種類が見つからないものは null．</summary>
    private readonly Dictionary<string, EmulatorKind?> _emulators = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>監視フォルダ．入れ子のときに内側が先に当たるよう，長い順に並べる．</summary>
    private readonly IReadOnlyList<string> _watchFolders;

    /// <summary>設定と Steam の索引から分類器を作る．</summary>
    public ProcessClassifier(RecorderSettings settings, SteamLibraryIndex steam)
    {
        _settings = settings;
        _steam = steam;
        foreach (var emulator in settings.Emulators)
        {
            if (!string.IsNullOrWhiteSpace(emulator.ExePath))
            {
                _emulators[PathNormalizer.Normalize(emulator.ExePath)] = settings.FindKind(emulator.KindId);
            }
        }

        _watchFolders = settings.WatchFolders
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(PathNormalizer.Normalize)
            .OrderByDescending(folder => folder.Length)
            .ToList();
    }

    /// <summary>exe を分類する．</summary>
    public Classification Classify(string exePath)
    {
        var path = PathNormalizer.Normalize(exePath);

        if (_emulators.TryGetValue(path, out var kind))
        {
            return kind is null ? IgnoredResult : new Classification.Emulator(kind);
        }

        var fileName = Path.GetFileName(path);
        if (_settings.ExcludedExePatterns.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, fileName, ignoreCase: true))
            || _settings.ExcludedFolders.Any(folder => PathNormalizer.IsUnder(path, folder)))
        {
            return IgnoredResult;
        }

        if (_steam.TryResolve(path, out var app))
        {
            return new Classification.Steam(app);
        }

        foreach (var folder in _watchFolders)
        {
            if (PathNormalizer.IsUnder(path, folder))
            {
                return new Classification.Folder(GameNameUnder(path, folder));
            }
        }

        return IgnoredResult;
    }

    /// <summary>監視フォルダの直下のフォルダ名をゲーム名にする．exe が直下にあるときは，exe の名前を使う．</summary>
    private static string GameNameUnder(string path, string folder)
    {
        var rest = path[(folder.Length + 1)..];
        var end = rest.IndexOf('\\');
        return end < 0 ? Path.GetFileNameWithoutExtension(rest) : rest[..end];
    }
}
