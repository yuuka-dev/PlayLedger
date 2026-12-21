namespace YuukaDev.PlayLedger.Core.Steam;

/// <summary>VDF（Steam の設定ファイルの形式）の 1 要素．値を持つ葉か，子を持つ枝のどちらか．</summary>
public sealed class VdfNode
{
    private static readonly IReadOnlyDictionary<string, VdfNode> NoChildren =
        new Dictionary<string, VdfNode>(StringComparer.OrdinalIgnoreCase);

    internal VdfNode(string value)
    {
        Value = value;
        Children = NoChildren;
    }

    internal VdfNode(IReadOnlyDictionary<string, VdfNode> children) => Children = children;

    /// <summary>葉のときの値．枝のときは null．</summary>
    public string? Value { get; }

    /// <summary>子の一覧．キーは大文字小文字を区別しない．葉のときは空．</summary>
    public IReadOnlyDictionary<string, VdfNode> Children { get; }

    /// <summary>キーで子を引く．なければ null．</summary>
    public VdfNode? this[string key] => Children.TryGetValue(key, out var child) ? child : null;
}
