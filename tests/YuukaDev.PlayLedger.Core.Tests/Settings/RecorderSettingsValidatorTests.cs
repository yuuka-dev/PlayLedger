namespace YuukaDev.PlayLedger.Core.Tests;

public class RecorderSettingsValidatorTests
{
    private const string Emu = @"E:\Emu\emu.exe";

    /// <summary>「ここに書いた場所だけが存在する」ことにして検査する．</summary>
    private static IReadOnlyList<SettingsWarning> Validate(RecorderSettings settings, params string[] existing)
    {
        var set = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return RecorderSettingsValidator.Validate(settings, set.Contains, set.Contains);
    }

    [Fact]
    public void Default_HasNoWarnings() => Assert.Empty(Validate(RecorderSettings.Default));

    // KindId の打ち間違い（pcsx2-qt のつもりで pcsx2）は，何も記録されないまま黙って通っていた
    [Fact]
    public void UnknownEmulatorKind_IsReported()
    {
        var s = RecorderSettings.Default with { Emulators = [new(Emu, "pcsx2")] };
        Assert.Equal([new SettingsWarning(SettingsWarningKind.UnknownEmulatorKind, "pcsx2")], Validate(s, Emu));
    }

    [Fact]
    public void PresetAndCustomKinds_AreAccepted()
    {
        var s = RecorderSettings.Default with
        {
            Emulators = [new(Emu, "PCSX2-QT"), new(@"E:\Emu\mine.exe", "mine")],
            CustomEmulatorKinds = [new("mine", "Mine", "X", "^(?<title>.+)$")],
        };
        Assert.Empty(Validate(s, Emu, @"E:\Emu\mine.exe"));
    }

    [Theory]
    [InlineData("(")]                 // 正規表現として誤り
    [InlineData("^(.+)$")]            // title グループがない
    public void UnusableTitlePattern_IsReported(string pattern)
    {
        var s = RecorderSettings.Default with { CustomEmulatorKinds = [new("mine", "Mine", "X", pattern)] };
        Assert.Equal([new SettingsWarning(SettingsWarningKind.UnusableTitlePattern, $"mine: {pattern}")], Validate(s));
    }

    // 相対パスや「E:」は，記録係の作業フォルダ次第で別の場所を指す
    [Fact]
    public void PathsThatAreNotAbsolute_AreReported()
    {
        var s = RecorderSettings.Default with
        {
            WatchFolders = ["Games", "E:"],
            ExcludedFolders = ["_notGame"],
            Emulators = [new("emu.exe", "vbam")],
        };
        Assert.Equal(
            [
                new SettingsWarning(SettingsWarningKind.PathNotAbsolute, "Games"),
                new SettingsWarning(SettingsWarningKind.PathNotAbsolute, "E:"),
                new SettingsWarning(SettingsWarningKind.PathNotAbsolute, "_notGame"),
                new SettingsWarning(SettingsWarningKind.PathNotAbsolute, "emu.exe"),
            ],
            Validate(s));
    }

    [Fact]
    public void MissingWatchFolder_IsReported()
    {
        var s = RecorderSettings.Default with { WatchFolders = [@"E:\Games", @"F:\Gone"] };
        Assert.Equal([new SettingsWarning(SettingsWarningKind.WatchFolderNotFound, @"F:\Gone")], Validate(s, @"E:\Games"));
    }

    [Fact]
    public void MissingEmulatorExe_IsReported()
    {
        var s = RecorderSettings.Default with { Emulators = [new(Emu, "vbam")] };
        Assert.Equal([new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, Emu)], Validate(s));
    }

    // 除外フォルダは，なくても記録が止まるわけではないので，見つからなくても注意にしない
    [Fact]
    public void MissingExcludedFolder_IsNotReported()
    {
        var s = RecorderSettings.Default with { ExcludedFolders = [@"E:\Games\_gone"] };
        Assert.Empty(Validate(s));
    }

    // 空の項目は記録係が読み飛ばすだけなので，注意にしない
    [Fact]
    public void BlankEntries_AreNotReported()
    {
        var s = RecorderSettings.Default with
        {
            WatchFolders = ["", "  "],
            ExcludedFolders = [""],
            Emulators = [new(" ", "no-such-kind")],
        };
        Assert.Empty(Validate(s));
    }

    // 引数を省いたときは，実物のフォルダとファイルで確かめる
    [Fact]
    public void Validate_ChecksTheRealFileSystemByDefault()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var exe = Path.Combine(directory, "emu.exe");
        File.WriteAllText(exe, "x");
        try
        {
            var goneFolder = Path.Combine(directory, "gone");
            var goneExe = Path.Combine(directory, "gone.exe");
            var s = RecorderSettings.Default with
            {
                WatchFolders = [directory, goneFolder],
                Emulators = [new(exe, "vbam"), new(goneExe, "vbam")],
            };
            Assert.Equal(
                [
                    new SettingsWarning(SettingsWarningKind.WatchFolderNotFound, goneFolder),
                    new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, goneExe),
                ],
                RecorderSettingsValidator.Validate(s));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // README が案内する例のファイルが，そのまま取り込めて，種類やパスの書き方の注意が出ないこと
    [Fact]
    public void ExampleSettingsFile_ImportsWithoutWarnings()
    {
        using var t = TestDb.Create();
        var json = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "examples", "recorder-settings.example.json"));
        var imported = new SettingsRepository(t.Db).ImportRecorderSettings(json, T("10:00:00"));
        Assert.NotEmpty(imported.Settings.WatchFolders);
        Assert.NotEmpty(imported.Settings.Emulators);
        Assert.Empty(imported.Skipped);

        // 例に書いた場所はこの PC にないので，「ある」ことにして確かめる．
        Assert.Empty(RecorderSettingsValidator.Validate(imported.Settings, _ => true, _ => true));
    }

    [Fact]
    public void Describe_Japanese_NamesTheValue()
    {
        var line = new SettingsWarning(SettingsWarningKind.UnknownEmulatorKind, "pcsx2").Describe(Localizer.Load("ja"));
        Assert.Contains("pcsx2", line);
        Assert.Contains("エミュレータの種類", line);
    }

    // 訳し漏れ，キーの打ち間違い，値を入れる場所（{0}）の書き忘れを見つける
    [Fact]
    public void EveryWarningKind_HasTextThatNamesTheValue_InEveryLanguage()
    {
        foreach (var id in Languages.All)
        {
            var text = Localizer.Load(id);
            foreach (var kind in Enum.GetValues<SettingsWarningKind>())
            {
                var line = new SettingsWarning(kind, "<値>").Describe(text);
                Assert.Contains("<値>", line);
                Assert.DoesNotContain("settings.warning.", line);
            }
        }
    }
}
