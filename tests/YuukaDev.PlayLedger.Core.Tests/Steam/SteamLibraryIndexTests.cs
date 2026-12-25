namespace YuukaDev.PlayLedger.Core.Tests;

public class SteamLibraryIndexTests
{
    private static SteamFixture MakeSteam() => SteamFixture.Create();

    [Fact]
    public void Load_ReadsAllLibraries()
    {
        using var s = MakeSteam();
        Assert.Equal(2, SteamLibraryIndex.Load(s.SteamPath).LibraryPaths.Count);
    }

    [Fact]
    public void TryResolve_ExeUnderInstallDir_ReturnsApp()
    {
        using var s = MakeSteam();
        var idx = SteamLibraryIndex.Load(s.SteamPath);
        Assert.True(idx.TryResolve(Path.Combine(s.Library2, @"steamapps\common\Factorio\bin\x64\factorio.exe"), out var app));
        Assert.Equal(new SteamApp("427520", "Factorio", "Factorio"), app);
    }

    [Fact]
    public void TryResolve_GameInSteamFolderItself_ReturnsApp()
    {
        using var s = MakeSteam();
        var idx = SteamLibraryIndex.Load(s.SteamPath);
        Assert.True(idx.TryResolve(Path.Combine(s.SteamPath, @"steamapps\common\Timberborn\Timberborn.exe"), out var app));
        Assert.Equal("1062090", app!.AppId);
    }

    // インストール先は，common の直下のフォルダ
    [Fact]
    public void TryResolve_WithInstallPath_ReturnsFolderUnderCommon()
    {
        using var s = MakeSteam();
        var idx = SteamLibraryIndex.Load(s.SteamPath);

        Assert.True(idx.TryResolve(Path.Combine(s.Library2, @"steamapps\common\Factorio\bin\x64\factorio.exe"), out var app, out var installPath));

        Assert.Equal("427520", app.AppId);
        Assert.Equal(Path.Combine(s.Library2, @"steamapps\common\Factorio"), installPath, ignoreCase: true);
    }

    // Review Focus 3
    [Fact]
    public void TryResolve_IsCaseInsensitive_AndAcceptsForwardSlashes()
    {
        using var s = MakeSteam();
        var idx = SteamLibraryIndex.Load(s.SteamPath);
        var p = Path.Combine(s.Library2, @"steamapps\common\Factorio\bin\factorio.exe").ToUpperInvariant().Replace('\\', '/');
        Assert.True(idx.TryResolve(p, out _));
    }

    [Fact]
    public void TryResolve_SteamClientItself_ReturnsFalse()
    {
        using var s = MakeSteam();
        Assert.False(SteamLibraryIndex.Load(s.SteamPath).TryResolve(Path.Combine(s.SteamPath, "steam.exe"), out _));
    }

    // "Factorio" と "Factorio Demo" を取り違えない
    [Fact]
    public void TryResolve_InstallDirIsPrefixOfAnother_DoesNotMatch()
    {
        using var s = MakeSteam();
        var idx = SteamLibraryIndex.Load(s.SteamPath);
        Assert.False(idx.TryResolve(Path.Combine(s.Library2, @"steamapps\common\Factorio Demo\x.exe"), out _));
    }

    [Fact]
    public void TryResolve_FileDirectlyUnderCommon_ReturnsFalse()
    {
        using var s = MakeSteam();
        Assert.False(SteamLibraryIndex.Load(s.SteamPath).TryResolve(Path.Combine(s.Library2, @"steamapps\common\Factorio"), out _));
    }

    [Fact]
    public void Empty_ResolvesNothing()
    {
        Assert.Empty(SteamLibraryIndex.Empty.LibraryPaths);
        Assert.False(SteamLibraryIndex.Empty.TryResolve(@"C:\x\y.exe", out _));
    }

    // Review Focus 5
    [Fact]
    public void Load_MissingSteam_ReturnsEmptyIndex()
    {
        Assert.Empty(SteamLibraryIndex.Load(@"Z:\no\such\steam").LibraryPaths);
    }

    // Review Focus 5
    [Fact]
    public void Load_BrokenLibraryFoldersVdf_ReturnsEmptyIndex()
    {
        using var s = MakeSteam();
        File.WriteAllText(Path.Combine(s.SteamPath, @"steamapps\libraryfolders.vdf"), "{{{");
        Assert.Empty(SteamLibraryIndex.Load(s.SteamPath).LibraryPaths);
    }

    // Review Focus 5
    [Fact]
    public void Load_OneBrokenManifest_SkipsItAndKeepsOthers()
    {
        using var s = MakeSteam();
        File.WriteAllText(Path.Combine(s.Library2, @"steamapps\appmanifest_999.acf"), "broken");
        Assert.True(SteamLibraryIndex.Load(s.SteamPath).TryResolve(Path.Combine(s.Library2, @"steamapps\common\Factorio\f.exe"), out _));
    }

    // Review Focus 5: ライブラリの 1 つが外付けドライブで，つながっていない
    [Fact]
    public void Load_LibraryFolderMissingOnDisk_KeepsOtherLibraries()
    {
        using var s = MakeSteam();
        Directory.Delete(s.Library2, recursive: true);
        var idx = SteamLibraryIndex.Load(s.SteamPath);
        Assert.True(idx.TryResolve(Path.Combine(s.SteamPath, @"steamapps\common\Timberborn\Timberborn.exe"), out _));
    }

    [Fact]
    public void SteamDefaults_IgnoresCommonRedistributables()
    {
        Assert.Contains("228980", SteamDefaults.IgnoredAppIds);
    }
}
