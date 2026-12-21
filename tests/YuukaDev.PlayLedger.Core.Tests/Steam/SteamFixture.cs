namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>
/// 一時フォルダに作る，にせの Steam．
/// <c>Root\Steam</c>（本体兼ライブラリ 1）に Timberborn，<c>Root\SteamLibrary</c>（ライブラリ 2）に Factorio を入れてある．
/// </summary>
public sealed class SteamFixture : IDisposable
{
    private SteamFixture(string root)
    {
        Root = root;
        SteamPath = Path.Combine(root, "Steam");
        Library2 = Path.Combine(root, "SteamLibrary");
    }

    public string Root { get; }

    public string SteamPath { get; }

    public string Library2 { get; }

    public static SteamFixture Create()
    {
        var s = new SteamFixture(Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(Path.Combine(s.SteamPath, "steamapps"));
        Directory.CreateDirectory(Path.Combine(s.Library2, "steamapps"));
        File.WriteAllText(
            Path.Combine(s.SteamPath, "steamapps", "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n"
            + $"\t\"0\"\n\t{{\n\t\t\"path\"\t\t\"{Escape(s.SteamPath)}\"\n\t\t\"apps\"\n\t\t{{\n\t\t\t\"1062090\"\t\t\"123\"\n\t\t}}\n\t}}\n"
            + $"\t\"1\"\n\t{{\n\t\t\"path\"\t\t\"{Escape(s.Library2)}\"\n\t}}\n"
            + "}\n");
        s.AddApp(s.SteamPath, "1062090", "Timberborn", "Timberborn");
        s.AddApp(s.Library2, "427520", "Factorio", "Factorio");
        return s;
    }

    public void AddApp(string libraryPath, string appId, string name, string installDir)
    {
        File.WriteAllText(
            Path.Combine(libraryPath, "steamapps", $"appmanifest_{appId}.acf"),
            $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{appId}\"\n\t\"name\"\t\t\"{name}\"\n\t\"installdir\"\t\t\"{installDir}\"\n}}\n");
        Directory.CreateDirectory(Path.Combine(libraryPath, "steamapps", "common", installDir));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // 消せなくてもテストの結果には関係しない．
        }
    }

    private static string Escape(string path) => path.Replace(@"\", @"\\");
}
