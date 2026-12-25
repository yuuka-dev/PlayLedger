using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.DepartureLock.Tests;

public sealed class LockCommandsTests : IDisposable
{
    private const string Settings = """
        {
          "version": 1,
          "timeZoneId": "Tokyo Standard Time",
          "weekly": { "Wednesday": "20:00" },
          "overrides": [ { "date": "2026-12-30", "departure": null } ],
          "aiGames": [ { "kind": "Folder", "value": "Foo" } ]
        }
        """;

    private static readonly DateTimeOffset Now = new(2026, 12, 23, 1, 0, 0, TimeSpan.Zero);
    private static readonly Localizer Japanese = Localizer.Load(Languages.Japanese);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));

    public LockCommandsTests() => Directory.CreateDirectory(_directory);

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

    // 設定の JSON を，データベースに保存する
    [Fact]
    public void ApplySettings_SavesTheSettings()
    {
        var result = LockCommands.ApplySettings(DatabasePath, Settings, Now, Japanese);

        Assert.Empty(result.Warnings);
        Assert.Equal("Weekly: 1\nOverrides: 1\nAiGames: 1", result.Detail);
        Assert.Equal(new TimeOnly(20, 0), Current().Weekly[DayOfWeek.Wednesday]);
    }

    // 読めない JSON は例外にして（入口が，失敗として伝える），いまの設定は変えない
    [Fact]
    public void ApplySettings_BrokenJson_Throws_AndKeepsCurrent()
    {
        LockCommands.ApplySettings(DatabasePath, Settings, Now, Japanese);

        Assert.Throws<FormatException>(() => LockCommands.ApplySettings(DatabasePath, "{broken", Now, Japanese));

        Assert.Equal(new TimeOnly(20, 0), Current().Weekly[DayOfWeek.Wednesday]);
    }

    [Fact]
    public void InstallAutostart_CallsRegister_WithTheExePath()
    {
        const string Exe = @"C:\Apps\PlayLedger\YuukaDev.PlayLedger.Lock.exe";
        var registered = new List<string>();

        var result = LockCommands.InstallAutostart(Exe, registered.Add, Japanese);

        Assert.Equal([Exe], registered);
        Assert.Equal(Exe, result.Detail);
        Assert.Empty(result.Warnings);
    }

    // ビルドの出力先の exe でも登録はする．消えやすい場所だということは伝える
    [Fact]
    public void InstallAutostart_BuildOutput_ReturnsWarning()
    {
        const string Exe = @"C:\repo\src\Lock\bin\Release\net11.0-windows\YuukaDev.PlayLedger.Lock.exe";
        var registered = new List<string>();

        var result = LockCommands.InstallAutostart(Exe, registered.Add, Japanese);

        Assert.Equal([Exe], registered);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(Japanese["lock.cli.autostart_warning"], warning);
        Assert.Contains("出発ロックが止まります", warning); // 記録係の注意の文ではなく，止める役の文
    }

    // 言語を読むためだけに，データベースを作らない
    [Fact]
    public void LoadText_NoDatabaseYet_IsJapaneseAndCreatesNothing()
    {
        var logs = new List<string>();

        var text = LockCommands.LoadText(DatabasePath, logs.Add);

        Assert.Equal(Languages.Japanese, text.LanguageId);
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

        var text = LockCommands.LoadText(DatabasePath, logs.Add);

        Assert.Equal(Languages.English, text.LanguageId);
        Assert.Empty(logs);
    }

    // 自分の exe と，同じフォルダの記録係・画面の exe は，相手にしない
    [Fact]
    public void OwnExePaths_IncludesTheRecorderAndTheViewer()
    {
        var paths = LockCommands.OwnExePaths();

        Assert.Contains(Environment.ProcessPath!, paths);
        Assert.Contains(Path.Combine(AppContext.BaseDirectory, "YuukaDev.PlayLedger.Recorder.exe"), paths);
        Assert.Contains(Path.Combine(AppContext.BaseDirectory, "YuukaDev.PlayLedger.Viewer.exe"), paths);
    }

    private LockSettings Current()
    {
        using var db = PlayLedgerDatabase.Open(DatabasePath);
        return Assert.IsType<LockSettingsRead.Loaded>(new SettingsRepository(db).LoadLockSettings()).Settings;
    }
}
