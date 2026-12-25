using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>テスト用の，アンチチートの印の調べ．入れていない根は「印はない」と返す．</summary>
public sealed class FakeMarks : IAntiCheatMarkSource
{
    private readonly Dictionary<string, MarkState> _states = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>調べを頼まれた根（頼まれた順）．</summary>
    public List<string> Checked { get; } = [];

    public void Set(string rootPath, MarkState state) => _states[rootPath] = state;

    public MarkState Check(string rootPath)
    {
        Checked.Add(rootPath);
        return _states.TryGetValue(rootPath, out var state) ? state : MarkState.Clean;
    }
}
