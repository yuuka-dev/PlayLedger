namespace YuukaDev.PlayLedger.Core.Tests;

public class SettingsRepositoryTests
{
    [Fact]
    public void Load_Empty_ReturnsDefault()
    {
        using var t = TestDb.Create();
        var s = new SettingsRepository(t.Db).LoadRecorderSettings();
        Assert.Empty(s.WatchFolders);
        Assert.Equal(6, s.ExcludedExePatterns.Count);
    }

    [Fact]
    public void Default_ExcludesKnownHelperExes()
    {
        Assert.Equal(
            new[] { "unins*.exe", "*Updater*.exe", "UnityCrashHandler*.exe", "CrashReport*.exe", "DolphinTool.exe", "DSPTool.exe" },
            RecorderSettings.Default.ExcludedExePatterns);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        var s = RecorderSettings.Default with
        {
            WatchFolders = [@"E:\Games"],
            ExcludedFolders = [@"E:\Games\_notGame"],
            Emulators = [new(@"E:\Games\PCSX2\pcsx2-qt.exe", "pcsx2-qt")],
            CustomEmulatorKinds = [new("fceux", "FCEUX", "FC", "^FCEUX.*: (?<title>.+)$")],
        };
        r.SaveRecorderSettings(s, T("10:00:00"));
        var loaded = r.LoadRecorderSettings();
        Assert.Equal(s.WatchFolders, loaded.WatchFolders);
        Assert.Equal(s.ExcludedFolders, loaded.ExcludedFolders);
        Assert.Equal(s.Emulators, loaded.Emulators);
        Assert.Equal("FC", loaded.FindKind("fceux")!.Platform);
    }

    [Fact]
    public void Save_IncrementsRevision()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        var before = r.GetRevision();
        r.SaveRecorderSettings(RecorderSettings.Default, T("10:00:00"));
        Assert.Equal(before + 1, r.GetRevision());
        r.SaveRecorderSettings(RecorderSettings.Default, T("10:00:01"));
        Assert.Equal(before + 2, r.GetRevision());
    }

    [Fact]
    public void Load_BrokenJson_ReturnsDefault()
    {
        using var t = TestDb.Create();
        Exec(t.Db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('recorder','{broken',0)");
        Assert.Equal(6, new SettingsRepository(t.Db).LoadRecorderSettings().ExcludedExePatterns.Count);
    }

    // 古い版や手書きの JSON で項目が欠けていても，null のまま返さない
    [Fact]
    public void Load_JsonWithMissingOrNullLists_FillsThemIn()
    {
        using var t = TestDb.Create();
        Exec(t.Db, """INSERT INTO settings(key,value,updated_utc_ms) VALUES('recorder','{"WatchFolders":["E:\\Games"],"Emulators":null}',0)""");
        var s = new SettingsRepository(t.Db).LoadRecorderSettings();
        Assert.Equal([@"E:\Games"], s.WatchFolders);
        Assert.Empty(s.ExcludedFolders);
        Assert.Empty(s.Emulators);
        Assert.Empty(s.CustomEmulatorKinds);
        Assert.Equal(6, s.ExcludedExePatterns.Count);
    }

    // 手で書いた JSON に null や空が混ざっていても，使える項目だけ残す
    [Fact]
    public void Load_JsonWithNullOrBlankElements_DropsThem()
    {
        using var t = TestDb.Create();
        Exec(t.Db, """
            INSERT INTO settings(key,value,updated_utc_ms) VALUES('recorder',
            '{"WatchFolders":[null,"E:\\Games",""],
              "ExcludedExePatterns":[null,"a*.exe"],
              "Emulators":[null,{"ExePath":null,"KindId":"x"},{"ExePath":"E:\\e.exe","KindId":null},{"ExePath":"E:\\e.exe","KindId":"vbam"}],
              "CustomEmulatorKinds":[null,{"Id":"bad","DisplayName":"Bad","Platform":"P","TitlePattern":null},{"Id":"ok","DisplayName":null,"Platform":null,"TitlePattern":"^(?<title>.+)$"}]}',0)
            """);
        var s = new SettingsRepository(t.Db).LoadRecorderSettings();
        Assert.Equal([@"E:\Games"], s.WatchFolders);
        Assert.Equal(["a*.exe"], s.ExcludedExePatterns);
        Assert.Equal([new EmulatorRegistration(@"E:\e.exe", "vbam")], s.Emulators);
        Assert.Equal([new EmulatorKind("ok", "ok", "ok", "^(?<title>.+)$")], s.CustomEmulatorKinds);
    }

    // 画面ができるまで，設定は JSON のファイルから入れる
    [Fact]
    public void ImportRecorderSettings_SavesNormalizedSettings_AndBumpsRevision()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        var before = r.GetRevision();
        var imported = r.ImportRecorderSettings(
            """{"WatchFolders":["E:\\Games",null],"Emulators":[{"ExePath":"E:\\Games\\PCSX2\\pcsx2-qt.exe","KindId":"pcsx2-qt"}]}""",
            T("10:00:00"));
        Assert.Equal([@"E:\Games"], imported.Settings.WatchFolders);
        Assert.Empty(imported.Skipped);
        Assert.Equal(imported.Settings.WatchFolders, r.LoadRecorderSettings().WatchFolders);
        Assert.Equal([new EmulatorRegistration(@"E:\Games\PCSX2\pcsx2-qt.exe", "pcsx2-qt")], r.LoadRecorderSettings().Emulators);
        Assert.Equal(6, r.LoadRecorderSettings().ExcludedExePatterns.Count);
        Assert.Equal(before + 1, r.GetRevision());
    }

    // 片方だけ書いた項目（KindId の書き忘れなど）は記録されない．黙って捨てずに，読み飛ばしたことを返す
    [Fact]
    public void ImportRecorderSettings_HalfWrittenEntries_AreSkippedAndReported()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        var imported = r.ImportRecorderSettings(
            """
            {
              "Emulators": [
                { "ExePath": "E:\\Emu\\pcsx2-qt.exe" },
                { "ExePath": "E:\\Emu\\ppsspp.exe", "KindId": "" },
                { "ExePath": " ", "KindId": "vbam" },
                { "ExePath": "E:\\Emu\\dolphin.exe", "KindId": "dolphin" }
              ],
              "CustomEmulatorKinds": [
                { "Id": "mine", "DisplayName": "Mine" },
                { "Id": "blank", "TitlePattern": " " },
                { "TitlePattern": "^(?<title>.+)$" },
                { "DisplayName": "名前だけ" },
                { "Id": "ok", "TitlePattern": "^(?<title>.+)$" }
              ]
            }
            """,
            T("10:00:00"));

        Assert.Equal([new EmulatorRegistration(@"E:\Emu\dolphin.exe", "dolphin")], imported.Settings.Emulators);
        Assert.Equal("ok", Assert.Single(imported.Settings.CustomEmulatorKinds).Id);
        Assert.Equal(
            [
                new SettingsWarning(SettingsWarningKind.IncompleteEmulator, @"E:\Emu\pcsx2-qt.exe"),
                new SettingsWarning(SettingsWarningKind.IncompleteEmulator, @"E:\Emu\ppsspp.exe"),
                new SettingsWarning(SettingsWarningKind.IncompleteEmulator, "vbam"),
                new SettingsWarning(SettingsWarningKind.IncompleteEmulatorKind, "mine"),
                new SettingsWarning(SettingsWarningKind.IncompleteEmulatorKind, "blank"),
                new SettingsWarning(SettingsWarningKind.IncompleteEmulatorKind, "^(?<title>.+)$"),
                new SettingsWarning(SettingsWarningKind.IncompleteEmulatorKind, "名前だけ"),
            ],
            imported.Skipped);

        // 読み飛ばした項目は保存しない．
        Assert.Equal(imported.Settings.Emulators, r.LoadRecorderSettings().Emulators);
    }

    // 何も書いていない項目（null，空）は，読み飛ばしたことを伝えない（伝える中身がない）
    [Fact]
    public void ImportRecorderSettings_EmptyEntries_AreSkippedSilently()
    {
        using var t = TestDb.Create();
        var imported = new SettingsRepository(t.Db).ImportRecorderSettings(
            """{"WatchFolders":[null,""],"Emulators":[null,{},{"ExePath":"","KindId":" "}],"CustomEmulatorKinds":[null,{},{"Id":" ","Platform":""}]}""",
            T("10:00:00"));
        Assert.Empty(imported.Skipped);
        Assert.Empty(imported.Settings.WatchFolders);
        Assert.Empty(imported.Settings.Emulators);
        Assert.Empty(imported.Settings.CustomEmulatorKinds);
    }

    // 項目名の打ち間違いを黙って無視しない（その項目が既定値に戻ってしまうため）
    [Fact]
    public void ImportRecorderSettings_UnknownProperty_ThrowsAndNamesIt()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        var e = Assert.Throws<FormatException>(() => r.ImportRecorderSettings("""{"WatchFolder":["E:\\Games"]}""", T("10:00:00")));
        Assert.Contains("WatchFolder", e.Message);
        Assert.Equal(0, r.GetRevision());
    }

    // 同じ項目名を 2 回書いたら止める（後ろに書いたほうだけが残り，前に書いたほうが黙って捨てられるため）．
    // 大文字と小文字だけが違う名前も，同じ項目として数える
    [Theory]
    [InlineData("""{"WatchFolders":["E:\\A"],"WatchFolders":["E:\\B"]}""", "WatchFolders")]
    [InlineData("""{"WatchFolders":["E:\\A"],"watchfolders":["E:\\B"]}""", "WatchFolders")]
    [InlineData("""{"Emulators":[{"ExePath":"E:\\e.exe","KindId":"vbam","KindId":"dolphin"}]}""", "KindId")]
    public void ImportRecorderSettings_DuplicateProperty_ThrowsNamesItAndKeepsCurrentSettings(string json, string duplicated)
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        r.SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [@"E:\Games"] }, T("10:00:00"));
        var e = Assert.Throws<FormatException>(() => r.ImportRecorderSettings(json, T("10:00:01")));
        Assert.Contains(duplicated, e.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal([@"E:\Games"], r.LoadRecorderSettings().WatchFolders);
        Assert.Equal(1, r.GetRevision());
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("null")]
    [InlineData("[1,2]")]
    public void ImportRecorderSettings_InvalidJson_ThrowsAndKeepsCurrentSettings(string json)
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        r.SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [@"E:\Games"] }, T("10:00:00"));
        Assert.Throws<FormatException>(() => r.ImportRecorderSettings(json, T("10:00:01")));
        Assert.Equal([@"E:\Games"], r.LoadRecorderSettings().WatchFolders);
    }

    [Fact]
    public void FindKind_PresetWinsOverCustomWithSameId()
    {
        var s = RecorderSettings.Default with { CustomEmulatorKinds = [new("dolphin", "偽物", "X", "^(?<title>.+)$")] };
        Assert.Equal("Wii・GC", s.FindKind("dolphin")!.Platform);
    }

    [Fact]
    public void FindKind_UnknownId_ReturnsNull()
    {
        Assert.Null(RecorderSettings.Default.FindKind("no-such-kind"));
    }

    [Fact]
    public void Language_DefaultsToJa_AndRoundTrips()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        Assert.Equal("ja", r.GetLanguage());
        r.SetLanguage("ja-kansai", T("10:00:00"));
        Assert.Equal("ja-kansai", r.GetLanguage());
    }

    // 言語を替えたことを，記録係が，設定の版の番号で知る
    [Fact]
    public void SetLanguage_BumpsRevision()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        var before = r.GetRevision();
        r.SetLanguage("en", T("10:00:00"));
        Assert.Equal(before + 1, r.GetRevision());
        Assert.Equal("en", r.GetLanguage());
    }

    // テーマは，設定するまで null．保存した値は，そのまま読める
    [Fact]
    public void Theme_DefaultsToNull_AndRoundTrips()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        Assert.Null(r.GetTheme());
        r.SetTheme("white", T("10:00:00"));
        Assert.Equal("white", r.GetTheme());
    }

    // テーマは記録係に関わらないので，記録係に設定を読み直させない
    [Fact]
    public void SetTheme_DoesNotBumpRevision()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        var before = r.GetRevision();
        r.SetTheme("jirai", T("10:00:00"));
        Assert.Equal(before, r.GetRevision());
    }

    // テーマを足しても，記録の設定には触れない
    [Fact]
    public void SetLanguageAndTheme_LeaveTheRecorderSettingsAlone()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        r.SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [@"D:\Games"] }, T("10:00:00"));
        r.SetLanguage("ja-menhera", T("10:00:01"));
        r.SetTheme("menhera-pink", T("10:00:02"));
        Assert.Equal([@"D:\Games"], r.LoadRecorderSettings().WatchFolders);
    }
}
