using System.Text;

namespace YuukaDev.PlayLedger.Core.Steam;

/// <summary>
/// VDF のテキストを読む．扱うのは「引用符つきの文字列」「<c>{</c>」「<c>}</c>」「<c>//</c> コメント」だけ．
/// Steam の <c>libraryfolders.vdf</c> と <c>appmanifest_*.acf</c> を読むにはこれで足りる．
/// </summary>
public static class VdfParser
{
    /// <summary>入れ子の深さの上限．壊れたファイルでスタックを使い切らないようにする．</summary>
    private const int MaxDepth = 64;

    private enum TokenKind
    {
        End,
        Text,
        Open,
        Close,
    }

    /// <summary>VDF を読んで，最上位の要素を子に持つ枝を返す．</summary>
    /// <exception cref="FormatException">形式が壊れている．</exception>
    public static VdfNode Parse(string text)
    {
        var position = 0;
        return new VdfNode(ParseBlock(text, ref position, depth: 0));
    }

    private static Dictionary<string, VdfNode> ParseBlock(string text, ref int position, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new FormatException("VDF の入れ子が深すぎます．");
        }

        var children = new Dictionary<string, VdfNode>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var (kind, key) = Next(text, ref position);
            switch (kind)
            {
                case TokenKind.End when depth == 0:
                case TokenKind.Close when depth > 0:
                    return children;
                case TokenKind.Text:
                    break;
                default:
                    throw new FormatException("VDF の括弧の対応が取れていません．");
            }

            var (valueKind, value) = Next(text, ref position);
            children[key] = valueKind switch
            {
                TokenKind.Text => new VdfNode(value),
                TokenKind.Open => new VdfNode(ParseBlock(text, ref position, depth + 1)),
                _ => throw new FormatException($"VDF のキー「{key}」に値がありません．"),
            };
        }
    }

    private static (TokenKind Kind, string Text) Next(string text, ref int position)
    {
        while (position < text.Length)
        {
            var c = text[position];
            if (char.IsWhiteSpace(c))
            {
                position++;
            }
            else if (c == '/' && position + 1 < text.Length && text[position + 1] == '/')
            {
                var lineEnd = text.IndexOf('\n', position);
                position = lineEnd < 0 ? text.Length : lineEnd + 1;
            }
            else
            {
                break;
            }
        }

        if (position >= text.Length)
        {
            return (TokenKind.End, string.Empty);
        }

        switch (text[position])
        {
            case '{':
                position++;
                return (TokenKind.Open, string.Empty);
            case '}':
                position++;
                return (TokenKind.Close, string.Empty);
            case '"':
                position++;
                return (TokenKind.Text, ReadQuoted(text, ref position));
            default:
                throw new FormatException($"VDF に解釈できない文字があります（位置 {position}）．");
        }
    }

    private static string ReadQuoted(string text, ref int position)
    {
        var builder = new StringBuilder();
        while (position < text.Length)
        {
            var c = text[position++];
            if (c == '"')
            {
                return builder.ToString();
            }

            if (c == '\\' && position < text.Length)
            {
                var escaped = text[position++];
                builder.Append(escaped switch
                {
                    'n' => '\n',
                    't' => '\t',
                    _ => escaped,
                });
            }
            else
            {
                builder.Append(c);
            }
        }

        throw new FormatException("VDF の文字列が閉じていません．");
    }
}
