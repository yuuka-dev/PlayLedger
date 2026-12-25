using System.IO.Enumeration;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Steam;

namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>
/// exe の場所から，それを何として記録するかを決める．
/// 順番: PlayLedger 自身 → 登録したエミュレータ → 除外 → Steam → 監視フォルダ → それ以外は記録しない．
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

    /// <summary>
    /// PlayLedger 自身の exe（正規化したパス）．常駐するので，監視フォルダの下に置かれていても記録しない．
    /// フォルダごとではなく exe だけを除く（同じフォルダに置いたゲームの記録を止めないため）．
    /// </summary>
    private readonly HashSet<string> _ownExePaths;

    /// <summary>設定と Steam の索引から分類器を作る．</summary>
    /// <param name="settings">記録の設定．</param>
    /// <param name="steam">Steam のライブラリの索引．</param>
    /// <param name="ownExePaths">PlayLedger 自身の exe（記録係，画面）の場所．</param>
    public ProcessClassifier(RecorderSettings settings, SteamLibraryIndex steam, IEnumerable<string>? ownExePaths = null)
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

        _ownExePaths = (ownExePaths ?? [])
            .Where(own => !string.IsNullOrWhiteSpace(own))
            .Select(PathNormalizer.Normalize)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>exe を分類する．</summary>
    public Classification Classify(string exePath) => ClassifyWithRoot(exePath).Classification;

    /// <summary>
    /// 分類と，組の根．Steam はインストール先のフォルダ，監視フォルダは直下のフォルダ（直下に置いた exe は，その exe），
    /// エミュレータは exe．対象外は null．
    /// </summary>
    public (Classification Classification, string? RootPath) ClassifyWithRoot(string exePath)
    {
        var path = PathNormalizer.Normalize(exePath);

        if (_ownExePaths.Contains(path))
        {
            return (IgnoredResult, null);
        }

        if (_emulators.TryGetValue(path, out var kind))
        {
            return kind is null ? (IgnoredResult, null) : (new Classification.Emulator(kind), path);
        }

        var fileName = Path.GetFileName(path);
        if (_settings.ExcludedExePatterns.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, fileName, ignoreCase: true))
            || _settings.ExcludedFolders.Any(folder => PathNormalizer.IsUnder(path, folder)))
        {
            return (IgnoredResult, null);
        }

        if (_steam.TryResolve(path, out var app, out var installPath))
        {
            return (new Classification.Steam(app), installPath);
        }

        foreach (var folder in _watchFolders)
        {
            if (PathNormalizer.IsUnder(path, folder))
            {
                var (name, root) = GameUnder(path, folder);
                return (new Classification.Folder(name), root);
            }
        }

        return (IgnoredResult, null);
    }

    /// <summary>
    /// 監視フォルダの直下のフォルダ名をゲーム名にし，そのフォルダを根にする．
    /// exe が直下にあるときは，exe の名前をゲーム名にし，その exe を根にする．
    /// </summary>
    private static (string Name, string RootPath) GameUnder(string path, string folder)
    {
        var rest = path[(folder.Length + 1)..];
        var end = rest.IndexOf('\\');
        return end < 0
            ? (Path.GetFileNameWithoutExtension(rest), path)
            : (rest[..end], $@"{folder}\{rest[..end]}");
    }
}
