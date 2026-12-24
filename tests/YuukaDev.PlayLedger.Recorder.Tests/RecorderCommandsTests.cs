using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Recorder.Tests;

public sealed class RecorderCommandsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
    private static readonly Localizer Japanese = Localizer.Load(Languages.Japanese);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));

    public RecorderCommandsTests() => Directory.CreateDirectory(_directory);

    private string DatabasePath => Path.Combine(_directory, "playledger.db");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // 消せなくてもテストの結果には関係しない．
        }
    }

    /// <summary>一時フォルダに中身のないファイルを作る（「exe がある」ことにする）．</summary>
    private string Touch(string name)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, "x");
        return path;
    }

    /// <summary>パスを，JSON の文字列の中に書ける形にする．</summary>
    private static string Json(string path) => path.Replace(@"\", @"\\", StringComparison.Ordinal);

    // KindId の打ち間違いは，保存はするが，記録されないことを注意として返す
    [Fact]
    public void ApplySettings_MistypedKindId_SavesAndWarns()
    {
        var exe = Touch("pcsx2-qt.exe");
        var result = RecorderCommands.ApplySettings(
            DatabasePath, $$"""{"Emulators":[{"ExePath":"{{Json(exe)}}","KindId":"pcsx2"}]}""", Now, Japanese);

        Assert.Contains("pcsx2", Assert.Single(result.Warnings));
        Assert.Contains("Emulators: 1", result.Detail);

        using var db = PlayLedgerDatabase.Open(DatabasePath);
        Assert.Equal("pcsx2", Assert.Single(new SettingsRepository(db).LoadRecorderSettings().Emulators).KindId);
    }

    // KindId の書き忘れは読み飛ばされて，記録されない．「設定を入れました」だけで終わらせない
    [Fact]
    public void ApplySettings_HalfWrittenEmulator_WarnsThatItWasSkipped()
    {
        var exe = Touch("pcsx2-qt.exe");
        var result = RecorderCommands.ApplySettings(
            DatabasePath, $$"""{"Emulators":[{"ExePath":"{{Json(exe)}}"}]}""", Now, Japanese);

        Assert.Contains(exe, Assert.Single(result.Warnings));
        Assert.Contains("Emulators: 0", result.Detail);
    }

    // 読み飛ばした項目の注意と，保存した設定の注意は，どちらも出す
    [Fact]
    public void ApplySettings_SkippedEntryAndMissingFolder_WarnsAboutBoth()
    {
        var gone = Path.Combine(_directory, "gone");
        var result = RecorderCommands.ApplySettings(
            DatabasePath, $$"""{"WatchFolders":["{{Json(gone)}}"],"Emulators":[{"KindId":"vbam"}]}""", Now, Japanese);

        Assert.Equal(2, result.Warnings.Count);
        Assert.Contains(result.Warnings, warning => warning.Contains("vbam", StringComparison.Ordinal));
        Assert.Contains(result.Warnings, warning => warning.Contains(gone, StringComparison.Ordinal));
    }

    // 書いたとおりに記録される設定なら，注意はない
    [Fact]
    public void ApplySettings_UsableSettings_HasNoWarnings()
    {
        var exe = Touch("pcsx2-qt.exe");
        var result = RecorderCommands.ApplySettings(
            DatabasePath,
            $$"""{"WatchFolders":["{{Json(_directory)}}"],"Emulators":[{"ExePath":"{{Json(exe)}}","KindId":"pcsx2-qt"}]}""",
            Now,
            Japanese);

        Assert.Empty(result.Warnings);
        Assert.Equal("WatchFolders: 1\nExcludedFolders: 0\nEmulators: 1", result.Detail);
    }

    // JSON として読めないときは例外にする（入口が，失敗として伝える）
    [Fact]
    public void ApplySettings_BrokenJson_Throws() =>
        Assert.Throws<FormatException>(() => RecorderCommands.ApplySettings(DatabasePath, "{broken", Now, Japanese));

    [Fact]
    public void InstallAutostart_FixedLocation_RegistersWithoutWarnings()
    {
        const string Exe = @"C:\Apps\PlayLedger\YuukaDev.PlayLedger.Recorder.exe";
        var registered = new List<string>();
        var result = RecorderCommands.InstallAutostart(Exe, registered.Add, Japanese);

        Assert.Equal([Exe], registered);
        Assert.Equal(Exe, result.Detail);
        Assert.Empty(result.Warnings);
    }

    // ビルドの出力先の exe でも登録はする．消えやすい場所だということは伝える
    [Fact]
    public void InstallAutostart_BuildOutput_RegistersAndWarns()
    {
        const string Exe = @"C:\repo\src\Recorder\bin\Release\net11.0-windows\YuukaDev.PlayLedger.Recorder.exe";
        var registered = new List<string>();
        var result = RecorderCommands.InstallAutostart(Exe, registered.Add, Japanese);

        Assert.Equal([Exe], registered);
        Assert.Equal([Japanese["autostart.warning.build_output"]], result.Warnings);
    }

    // 登録できなかったら，成功の結果を作らない
    [Fact]
    public void InstallAutostart_RegistrationFails_Throws() =>
        Assert.Throws<InvalidOperationException>(() => RecorderCommands.InstallAutostart(
            @"C:\Apps\PlayLedger\YuukaDev.PlayLedger.Recorder.exe", _ => throw new InvalidOperationException("登録できない"), Japanese));

    // 言語を読むためだけに，データベースを作らない
    [Fact]
    public void LoadText_NoDatabaseYet_IsJapaneseAndCreatesNothing()
    {
        var logs = new List<string>();
        var text = RecorderCommands.LoadText(DatabasePath, logs.Add);

        Assert.Equal(Japanese["tray.tooltip"], text["tray.tooltip"]);
        Assert.False(File.Exists(DatabasePath));
        Assert.Empty(logs);
    }

    [Fact]
    public void LoadText_UsesTheLanguageSavedInTheDatabase()
    {
        using (var db = PlayLedgerDatabase.Open(DatabasePath))
        {
            new SettingsRepository(db).SetLanguage(Languages.English, Now);
        }

        var logs = new List<string>();
        var text = RecorderCommands.LoadText(DatabasePath, logs.Add);

        Assert.Equal(Localizer.Load(Languages.English)["tray.tooltip"], text["tray.tooltip"]);
        Assert.Empty(logs);
    }

    // 起動のときに言語を読めなかったら，日本語を起動の文言にして，読めなかったことをログに残す（動き出したあとは，記録係が設定の言語を読み直す）
    [Fact]
    public void LoadText_DatabaseCannotBeRead_IsJapaneseAndLogsIt()
    {
        File.WriteAllText(DatabasePath, new string('x', 4096));     // データベースではないファイル
        var logs = new List<string>();
        var text = RecorderCommands.LoadText(DatabasePath, logs.Add);

        Assert.Equal(Japanese["tray.tooltip"], text["tray.tooltip"]);
        Assert.StartsWith("error could not read the language setting", Assert.Single(logs), StringComparison.Ordinal);
    }
}
