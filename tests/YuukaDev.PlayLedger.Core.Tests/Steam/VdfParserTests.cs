namespace YuukaDev.PlayLedger.Core.Tests;

public class VdfParserTests
{
    private const string Sample = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"D:\\\\SteamLibrary\"\n\t}\n}\n";

    [Fact]
    public void Parse_NestedBlocks_ReadsValuesAndUnescapesBackslashes()
    {
        var root = VdfParser.Parse(Sample);
        Assert.Equal(@"C:\Program Files (x86)\Steam", root["libraryfolders"]!["0"]!["path"]!.Value);
        Assert.Equal(@"D:\SteamLibrary", root["LibraryFolders"]!["1"]!["PATH"]!.Value);
    }

    [Fact]
    public void Parse_SkipsLineComments()
    {
        Assert.Equal("v", VdfParser.Parse("// c\n\"a\"\n{\n\t\"k\"\t\"v\" // tail\n}\n")["a"]!["k"]!.Value);
    }

    [Fact]
    public void Parse_EscapedQuoteInsideString_IsKept()
    {
        Assert.Equal("say \"hi\"", VdfParser.Parse("\"k\"\t\"say \\\"hi\\\"\"")["k"]!.Value);
    }

    [Fact]
    public void Indexer_MissingKey_ReturnsNull()
    {
        var root = VdfParser.Parse(Sample);
        Assert.Null(root["nope"]);
        Assert.Null(root["libraryfolders"]!["0"]!["path"]!["deeper"]);
    }

    [Theory]
    [InlineData("\"a\"\n{\n\t\"k\"\t\"v\"\n")]
    [InlineData("\"a\" \"b\" \"c\"")]
    [InlineData("{")]
    [InlineData("\"a\"\n{\n}\n}")]
    [InlineData("\"unterminated")]
    [InlineData("broken")]
    public void Parse_Malformed_ThrowsFormatException(string text) => Assert.Throws<FormatException>(() => VdfParser.Parse(text));
}
