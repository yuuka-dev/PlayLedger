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
}
