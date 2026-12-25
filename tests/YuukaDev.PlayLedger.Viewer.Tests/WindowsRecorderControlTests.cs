using System.IO;
using YuukaDev.PlayLedger.Platform.Windows;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 本物の窓口（<see cref="WindowsRecorderControl"/>）のテスト．
/// 本物の自動起動のタスク（schtasks），記録係のプロセス，本物の多重起動の印（<c>RecorderInstance.MutexName</c>）には，触らない．
/// 確かめるのは，次の道だけ: 一時フォルダの exe があるか，テストごとに作った，ほかと重ならない名前の印，
/// ない場所を渡したときの「記録係を起こす」と「自動起動を登録する」（どちらも，Windows のプログラムを起こす前に断る）．
/// 登録の確認・解除と，exe を渡した登録・起動は，ここでは呼ばない．
/// </summary>
public sealed class WindowsRecorderControlTests
{
    /// <summary>テストごとに作った，ほかと重ならない名前の印（名前つきの Mutex）．本物の印（<c>RecorderInstance.MutexName</c>）とは別の名前．</summary>
    private static string UniqueMutexName() => $@"Local\PlayLedgerTests.{Guid.NewGuid():N}";

    /// <summary>
    /// 窓口と，ログに書かれた行を作る．印の名前は，必ず，ほかと重ならないものにする（呼ばれても，本物の印を開かないように）．
    /// 自動起動の部品には，本物のタスクの名前ではなく，テスト用の名前を渡す．
    /// </summary>
    private static (WindowsRecorderControl Control, List<string> Log) Make(string exePath, string? mutexName = null)
    {
        var log = new List<string>();
        var registrar = new AutostartRegistrar($"PlayLedger Recorder Tests {Guid.NewGuid():N}");
        return (new WindowsRecorderControl(exePath, registrar, log.Add, mutexName ?? UniqueMutexName()), log);
    }

    // 記録係の exe が，その場所にあれば true（一時フォルダに，空のファイルを置く．起こさない）
    [Fact]
    public void RecorderExeExists_FileInTheFolder_IsTrue()
    {
        using var folder = new TempFolder();
        var exe = folder.File(ViewerDefaults.RecorderExeName);
        File.WriteAllBytes(exe, []);
        var (control, log) = Make(exe);

        Assert.True(control.RecorderExeExists());
        Assert.Empty(log);
    }

    // その場所に何もなければ false
    [Fact]
    public void RecorderExeExists_NoFile_IsFalse()
    {
        using var folder = new TempFolder();
        var exe = folder.File(ViewerDefaults.RecorderExeName);
        var (control, _) = Make(exe);

        Assert.False(control.RecorderExeExists());
    }

    // 印（名前つきの Mutex）を，テストが持っている間は，記録係が動いているものとして true．離したら false
    [Fact]
    public void IsRecorderRunning_MutexHeld_IsTrue()
    {
        var name = UniqueMutexName();
        var (control, _) = Make(@"E:\Recorder\" + ViewerDefaults.RecorderExeName, name);

        using (new Mutex(initiallyOwned: false, name))
        {
            Assert.True(control.IsRecorderRunning());
        }

        Assert.False(control.IsRecorderRunning());
    }

    // 印がなければ false（開こうとして，印を作ってしまわない．続けて確かめても false のまま）
    [Fact]
    public void IsRecorderRunning_NoMutex_IsFalse()
    {
        var (control, _) = Make(@"E:\Recorder\" + ViewerDefaults.RecorderExeName);

        Assert.False(control.IsRecorderRunning());
        Assert.False(control.IsRecorderRunning());
    }

    // exe がない場所を渡して，記録係を起こそうとしたら，起こさずに false．ログは 1 行で，「error start recorder:」で始まる
    [Fact]
    public void TryStartRecorder_NoExe_IsFalseAndLogs()
    {
        using var folder = new TempFolder();
        var exe = folder.File(ViewerDefaults.RecorderExeName);
        Assert.False(File.Exists(exe));
        var (control, log) = Make(exe);

        var started = control.TryStartRecorder();

        Assert.False(started);
        var line = Assert.Single(log);
        Assert.StartsWith("error start recorder:", line, StringComparison.Ordinal);
    }

    // exe がない場所を渡して，自動起動を登録しようとしたら，false．ログは「error autostart:」で始まる．
    // （AutostartRegistrar.Install は，exe がないと，Windows のプログラム（schtasks）を起こす前に ArgumentException を投げる．
    // テスト用のタスクの名前を渡すので，本物のタスクにも触れない）
    [Fact]
    public void TryInstallAutostart_NoExe_IsFalseAndLogs()
    {
        using var folder = new TempFolder();
        var exe = folder.File(ViewerDefaults.RecorderExeName);
        Assert.False(File.Exists(exe));
        var (control, log) = Make(exe);

        var installed = control.TryInstallAutostart();

        Assert.False(installed);
        var line = Assert.Single(log);
        Assert.StartsWith("error autostart:", line, StringComparison.Ordinal);
        Assert.Contains(nameof(ArgumentException), line, StringComparison.Ordinal);
    }
}
