using YuukaDev.PlayLedger.Viewer.Settings;
using static YuukaDev.PlayLedger.Viewer.Tests.SettingsTestData;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class StartupSectionViewModelTests
{
    // 窓口の操作の名前（代役が覚える名前と同じ）
    private const string ExeExistsOp = nameof(IRecorderControl.RecorderExeExists);
    private const string BuildOutputOp = nameof(IRecorderControl.IsBuildOutput);
    private const string InstalledOp = nameof(IRecorderControl.IsAutostartInstalled);
    private const string RunningOp = nameof(IRecorderControl.IsRecorderRunning);
    private const string InstallOp = nameof(IRecorderControl.TryInstallAutostart);
    private const string UninstallOp = nameof(IRecorderControl.TryUninstallAutostart);
    private const string StartOp = nameof(IRecorderControl.TryStartRecorder);

    /// <summary>全部を調べるときの，窓口の呼ばれ方（順番も決まり）．</summary>
    private static readonly string[] CheckEverything = [ExeExistsOp, BuildOutputOp, InstalledOp, RunningOp];

    /// <summary>節の裏側と，その代役（窓口）を作る．日本語．代役の最初の状態を指定できる．</summary>
    private static (StartupSectionViewModel Vm, FakeRecorderControl Control) Make(
        bool exeExists = true, bool buildOutput = false, bool installed = false, bool running = false)
    {
        var control = new FakeRecorderControl
        {
            ExeExists = exeExists,
            BuildOutput = buildOutput,
            AutostartInstalled = installed,
            RecorderRunning = running,
        };
        return (new StartupSectionViewModel(control, Ja), control);
    }

    /// <summary>条件がそろうまで待つ（上限 10 秒）．別のスレッドの呼び出しが，代役に入ったことを待つのに使う．</summary>
    private static void WaitUntil(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)), "上限の 10 秒までに，条件がそろいませんでした．");

    // 作っただけでは，何も調べない．最初は，スイッチは切れていて押せない．記録係は「止まっています」．「記録を始める」は出さない．
    // （代役が，登録済み・動いている，でも，exe がない，でも，作っただけでは，画面に出ない）
    [Fact]
    public void Constructor_ChecksNothing()
    {
        var (vm, control) = Make(installed: true, running: true);
        var (missing, missingControl) = Make(exeExists: false);

        Assert.Empty(control.Calls);
        Assert.Empty(missingControl.Calls);
        Assert.False(vm.CanToggleAutostart);
        Assert.False(vm.IsAutostartOn);
        Assert.False(vm.IsRecorderRunning);
        Assert.Equal(Ja["viewer.settings.startup.recorder_stopped"], vm.RecorderStateText);
        Assert.Equal("止まっています", vm.RecorderStateText);
        Assert.False(vm.CanStartRecorder);
        Assert.Null(vm.AutostartWarning);
        Assert.Null(vm.RecorderMissingNote);
        Assert.Null(vm.Message);
        Assert.False(vm.IsBusy);
        Assert.Null(missing.RecorderMissingNote);
        Assert.False(missing.CanToggleAutostart);
    }

    /// <summary>登録済み・動いている，と読んだあとの画面の値を確かめる（<c>RefreshAsync</c> と <c>ActivatedAsync</c> で同じ）．</summary>
    private static void AssertEverythingRead(StartupSectionViewModel vm, FakeRecorderControl control)
    {
        Assert.Equal(CheckEverything, control.Calls);
        Assert.True(vm.IsAutostartOn);
        Assert.True(vm.CanToggleAutostart);
        Assert.True(vm.IsRecorderRunning);
        Assert.Equal(Ja["viewer.settings.startup.recorder_running"], vm.RecorderStateText);
        Assert.Equal("動いています", vm.RecorderStateText);
        Assert.False(vm.CanStartRecorder);
        Assert.Null(vm.AutostartWarning);
        Assert.Null(vm.RecorderMissingNote);
        Assert.Null(vm.Message);
        Assert.False(vm.IsBusy);
    }

    // 節を選んだとき: exe があるか，ビルドの出力先か，登録されているか，動いているか，を全部調べて，全部を入れ替える
    [Fact]
    public async Task RefreshAsync_ReadsEverything()
    {
        var (vm, control) = Make(installed: true, running: true);

        await vm.RefreshAsync();

        AssertEverythingRead(vm, control);
    }

    // ウィンドウが前に出たときも，同じに全部を調べる
    [Fact]
    public async Task ActivatedAsync_ReadsEverything()
    {
        var (vm, control) = Make(installed: true, running: true);

        await vm.ActivatedAsync();

        AssertEverythingRead(vm, control);
    }

    // 5 秒ごとの調べは，記録係が動いているかだけを見る（自動起動は，Windows のプログラムを起こして調べるので，5 秒ごとには見ない）．
    // 代役のほかの状態を替えておいても，画面に出るのは，動いているかだけ（ほかは，前に調べたまま）
    [Fact]
    public async Task TickAsync_ChecksOnlyWhetherTheRecorderIsRunning()
    {
        var (vm, control) = Make(installed: true, running: false);
        await vm.RefreshAsync();
        Assert.False(vm.IsRecorderRunning);
        Assert.True(vm.CanStartRecorder);
        control.ClearCalls();
        control.RecorderRunning = true;
        control.AutostartInstalled = false;
        control.ExeExists = false;
        control.BuildOutput = true;

        await vm.TickAsync();

        Assert.Equal([RunningOp], control.Calls);
        Assert.Equal(0, control.CountOf(InstalledOp));
        Assert.True(vm.IsRecorderRunning);
        Assert.Equal("動いています", vm.RecorderStateText);
        Assert.False(vm.CanStartRecorder);
        Assert.True(vm.IsAutostartOn);
        Assert.True(vm.CanToggleAutostart);
        Assert.Null(vm.RecorderMissingNote);
        Assert.Null(vm.AutostartWarning);
    }

    // 切れているスイッチを押すと，登録して，調べ直して，スイッチが入る（知らせは出ない）
    [Fact]
    public async Task ToggleAutostartAsync_Off_InstallsAndTurnsOn()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        Assert.False(vm.IsAutostartOn);
        control.ClearCalls();

        await vm.ToggleAutostartAsync();

        Assert.Equal([InstallOp, InstalledOp], control.Calls);
        Assert.True(control.AutostartInstalled);
        Assert.True(vm.IsAutostartOn);
        Assert.Null(vm.Message);
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanToggleAutostart);
    }

    // 入っているスイッチを押すと，解除して，調べ直して，スイッチが切れる
    [Fact]
    public async Task ToggleAutostartAsync_On_UninstallsAndTurnsOff()
    {
        var (vm, control) = Make(installed: true);
        await vm.RefreshAsync();
        Assert.True(vm.IsAutostartOn);
        control.ClearCalls();

        await vm.ToggleAutostartAsync();

        Assert.Equal([UninstallOp, InstalledOp], control.Calls);
        Assert.False(control.AutostartInstalled);
        Assert.False(vm.IsAutostartOn);
        Assert.Null(vm.Message);
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanToggleAutostart);
    }

    // 登録できなかったら，スイッチは元（切れている）に戻って，「登録できませんでした」と知らせる．押し直せる．次に登録できたら，知らせは消える
    [Fact]
    public async Task ToggleAutostartAsync_InstallFails_TurnsBackOffAndTells()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        control.InstallSucceeds = false;

        await vm.ToggleAutostartAsync();

        Assert.False(vm.IsAutostartOn);
        Assert.Equal(Ja["viewer.settings.startup.install_failed"], vm.Message);
        Assert.Equal("自動起動を登録できませんでした．ログを確かめてください．", vm.Message);
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanToggleAutostart);

        control.InstallSucceeds = true;
        await vm.ToggleAutostartAsync();

        Assert.True(vm.IsAutostartOn);
        Assert.Null(vm.Message);
    }

    // 解除できなかったら，スイッチは元（入っている）のままで，「解除できませんでした」と知らせる
    [Fact]
    public async Task ToggleAutostartAsync_UninstallFails_StaysOnAndTells()
    {
        var (vm, control) = Make(installed: true);
        await vm.RefreshAsync();
        control.UninstallSucceeds = false;

        await vm.ToggleAutostartAsync();

        Assert.True(vm.IsAutostartOn);
        Assert.True(control.AutostartInstalled);
        Assert.Equal(Ja["viewer.settings.startup.uninstall_failed"], vm.Message);
        Assert.Equal("自動起動を解除できませんでした．ログを確かめてください．", vm.Message);
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanToggleAutostart);
    }

    // 登録している間（門で止めている間）は，スイッチは押したあとの向きで，押せない．次の押しは，窓口に届かない．終われば，結果の向きで押せるようになる
    [Fact]
    public async Task ToggleAutostartAsync_WhileWorking_ShowsTheNewPositionAndIsDisabled()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        using var gate = new ManualResetEventSlim();
        control.HoldNext(InstallOp, gate);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        var first = vm.ToggleAutostartAsync();
        WaitUntil(() => control.CountOf(InstallOp) == 1);

        Assert.True(vm.IsBusy);
        Assert.True(vm.IsAutostartOn);
        Assert.False(vm.CanToggleAutostart);
        Assert.False(vm.CanStartRecorder);
        Assert.Contains(nameof(StartupSectionViewModel.IsBusy), raised);
        Assert.Contains(nameof(StartupSectionViewModel.IsAutostartOn), raised);
        Assert.Contains(nameof(StartupSectionViewModel.CanToggleAutostart), raised);

        await vm.ToggleAutostartAsync();

        Assert.Equal(1, control.CountOf(InstallOp));
        Assert.Equal(0, control.CountOf(UninstallOp));

        gate.Set();
        await first;

        Assert.False(vm.IsBusy);
        Assert.True(vm.IsAutostartOn);
        Assert.True(vm.CanToggleAutostart);
        Assert.Equal(1, control.CountOf(InstallOp));
    }

    // 登録できたあとの調べ直しの間も，処理中のまま（押せない）．スイッチは，押したあとの向きのまま（調べ直しが終わるまで，前の向きに戻らない）
    [Fact]
    public async Task ToggleAutostartAsync_WhileRechecking_IsStillBusyAndKeepsTheNewPosition()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        using var gate = new ManualResetEventSlim();
        control.HoldNext(InstalledOp, gate);

        var toggle = vm.ToggleAutostartAsync();
        WaitUntil(() => control.CountOf(InstalledOp) == 2);

        Assert.Equal(1, control.CountOf(InstallOp));
        Assert.True(vm.IsBusy);
        Assert.True(vm.IsAutostartOn);
        Assert.False(vm.CanToggleAutostart);

        gate.Set();
        await toggle;

        Assert.False(vm.IsBusy);
        Assert.True(vm.IsAutostartOn);
        Assert.True(vm.CanToggleAutostart);
    }

    // exe がなく，切れているとき: 入れられない（押せない．押しても窓口に届かない）．「記録係が，画面と同じフォルダにありません」が出る．
    // exe がなく，入っているとき: 押せて，切れる（切ったあとは，exe がないので，もう入れられない）
    [Fact]
    public async Task RecorderExeMissing_CannotTurnOnButCanTurnOff()
    {
        var (off, offControl) = Make(exeExists: false, installed: false);
        await off.RefreshAsync();

        Assert.False(off.CanToggleAutostart);
        Assert.False(off.IsAutostartOn);
        Assert.Equal(Ja["viewer.settings.startup.recorder_missing"], off.RecorderMissingNote);
        Assert.Equal("記録係が，画面と同じフォルダにありません．", off.RecorderMissingNote);
        offControl.ClearCalls();

        await off.ToggleAutostartAsync();

        Assert.Empty(offControl.Calls);
        Assert.False(off.IsAutostartOn);
        Assert.Null(off.Message);

        var (on, onControl) = Make(exeExists: false, installed: true);
        await on.RefreshAsync();

        Assert.True(on.IsAutostartOn);
        Assert.True(on.CanToggleAutostart);
        Assert.Equal(Ja["viewer.settings.startup.recorder_missing"], on.RecorderMissingNote);
        onControl.ClearCalls();

        await on.ToggleAutostartAsync();

        Assert.Equal([UninstallOp, InstalledOp], onControl.Calls);
        Assert.False(onControl.AutostartInstalled);
        Assert.False(on.IsAutostartOn);
        Assert.False(on.CanToggleAutostart);
        Assert.Null(on.Message);
    }

    // 入っていて，exe がビルドの出力先にあるとき，注意が出る（いまある文言）．切れているとき，ビルドの出力先でないときは，出ない
    [Fact]
    public async Task AutostartOnFromTheBuildOutput_Warns()
    {
        var (warned, _) = Make(installed: true, buildOutput: true);
        var (off, _) = Make(installed: false, buildOutput: true);
        var (published, _) = Make(installed: true, buildOutput: false);

        await warned.RefreshAsync();
        await off.RefreshAsync();
        await published.RefreshAsync();

        Assert.Equal(Ja["autostart.warning.build_output"], warned.AutostartWarning);
        Assert.Null(off.AutostartWarning);
        Assert.Null(published.AutostartWarning);
    }

    // 注意は，登録した結果に合わせて出入りする（ビルドの出力先の exe を登録したら出て，解除したら消える）
    [Fact]
    public async Task AutostartWarning_FollowsTheRegistration()
    {
        var (vm, _) = Make(installed: false, buildOutput: true);
        await vm.RefreshAsync();
        Assert.Null(vm.AutostartWarning);

        await vm.ToggleAutostartAsync();

        Assert.Equal(Ja["autostart.warning.build_output"], vm.AutostartWarning);

        await vm.ToggleAutostartAsync();

        Assert.Null(vm.AutostartWarning);
    }

    // 記録係が止まっていて，exe があれば，「記録を始める」を出して押せる．動いているとき，exe がないときは，出さない
    [Fact]
    public async Task RecorderStopped_CanStartIt()
    {
        var (stopped, _) = Make(running: false);
        var (running, _) = Make(running: true);
        var (missing, _) = Make(exeExists: false, running: false);

        await stopped.RefreshAsync();
        await running.RefreshAsync();
        await missing.RefreshAsync();

        Assert.Equal("止まっています", stopped.RecorderStateText);
        Assert.True(stopped.CanStartRecorder);
        Assert.False(running.CanStartRecorder);
        Assert.False(missing.CanStartRecorder);
        Assert.Equal("止まっています", missing.RecorderStateText);
    }

    // 「記録を始める」を出すのは，調べ終わっていて，exe があり，記録係が止まっているときだけ（まだ調べていない，5 秒ごとの調べだけが済んだ，も出さない）
    [Fact]
    public async Task ShowsStartRecorder_OnlyWhenCheckedAndTheStoppedRecorderExists()
    {
        var (stopped, _) = Make(running: false);
        var (running, _) = Make(running: true);
        var (missing, _) = Make(exeExists: false);
        var (unread, _) = Make();
        var (ticked, _) = Make(running: false);
        var raised = new List<string?>();
        stopped.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await stopped.RefreshAsync();
        await running.RefreshAsync();
        await missing.RefreshAsync();
        await ticked.TickAsync();

        Assert.True(stopped.ShowsStartRecorder);
        Assert.Contains(nameof(StartupSectionViewModel.ShowsStartRecorder), raised);
        Assert.False(running.ShowsStartRecorder);
        Assert.False(missing.ShowsStartRecorder);
        Assert.False(unread.ShowsStartRecorder);
        Assert.False(ticked.ShowsStartRecorder);
    }

    // スイッチを押して，登録している間（門で止めている間）も，「記録を始める」は出したまま（出し入れで，行の高さが変わらないように）．押せるかは偽
    [Fact]
    public async Task ShowsStartRecorder_WhileRegistering_StaysTrueAndCannotStart()
    {
        var (vm, control) = Make(installed: false, running: false);
        await vm.RefreshAsync();
        using var gate = new ManualResetEventSlim();
        control.HoldNext(InstallOp, gate);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        var toggle = vm.ToggleAutostartAsync();
        WaitUntil(() => control.CountOf(InstallOp) == 1);

        Assert.True(vm.IsBusy);
        Assert.True(vm.ShowsStartRecorder);
        Assert.False(vm.CanStartRecorder);

        gate.Set();
        await toggle;

        Assert.True(vm.CanStartRecorder);
        Assert.DoesNotContain(nameof(StartupSectionViewModel.ShowsStartRecorder), raised);
    }

    // 「記録を始める」を押すと，記録係を起こす．起こせたら，知らせは出ない．動いているかは，次の調べで替わる（起こした直後には，調べ直さない）
    [Fact]
    public async Task StartRecorderAsync_Started_ShowsRunningOnTheNextTick()
    {
        var (vm, control) = Make(running: false);
        await vm.RefreshAsync();
        control.ClearCalls();

        await vm.StartRecorderAsync();

        Assert.Equal([StartOp], control.Calls);
        Assert.Null(vm.Message);
        Assert.False(vm.IsBusy);
        Assert.False(vm.IsRecorderRunning);
        Assert.Equal("止まっています", vm.RecorderStateText);

        await vm.TickAsync();

        Assert.True(vm.IsRecorderRunning);
        Assert.Equal("動いています", vm.RecorderStateText);
        Assert.False(vm.CanStartRecorder);
        Assert.Null(vm.Message);
    }

    // 起こせなかったら，「記録係を起動できませんでした」と知らせる．止まったまま．押し直せる．次に起こせたら，知らせは消える
    [Fact]
    public async Task StartRecorderAsync_Fails_Tells()
    {
        var (vm, control) = Make(running: false);
        await vm.RefreshAsync();
        control.StartSucceeds = false;

        await vm.StartRecorderAsync();

        Assert.Equal(Ja["viewer.settings.startup.start_failed"], vm.Message);
        Assert.Equal("記録係を起動できませんでした．ログを確かめてください．", vm.Message);
        Assert.False(vm.IsRecorderRunning);
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanStartRecorder);

        control.StartSucceeds = true;
        await vm.StartRecorderAsync();

        Assert.Null(vm.Message);
    }

    // 「記録を始める」を出していない間（動いている，exe がない，まだ調べていない）に押しても，何も起こさない
    [Fact]
    public async Task StartRecorderAsync_WhenItCannotStart_DoesNothing()
    {
        var (running, runningControl) = Make(running: true);
        var (missing, missingControl) = Make(exeExists: false);
        var (unread, unreadControl) = Make();
        await running.RefreshAsync();
        await missing.RefreshAsync();
        runningControl.ClearCalls();
        missingControl.ClearCalls();

        await running.StartRecorderAsync();
        await missing.StartRecorderAsync();
        await unread.StartRecorderAsync();

        Assert.Empty(runningControl.Calls);
        Assert.Empty(missingControl.Calls);
        Assert.Empty(unreadControl.Calls);
        Assert.Null(running.Message);
        Assert.Null(missing.Message);
    }

    // 起こしている間（門で止めている間）は，どちらも押せない．次の押しは，窓口に届かない
    [Fact]
    public async Task StartRecorderAsync_WhileWorking_IsDisabledAndIgnoresAnotherPress()
    {
        var (vm, control) = Make(running: false);
        await vm.RefreshAsync();
        using var gate = new ManualResetEventSlim();
        control.HoldNext(StartOp, gate);

        var first = vm.StartRecorderAsync();
        WaitUntil(() => control.CountOf(StartOp) == 1);

        Assert.True(vm.IsBusy);
        Assert.True(vm.ShowsStartRecorder);
        Assert.False(vm.CanStartRecorder);
        Assert.False(vm.CanToggleAutostart);

        await vm.StartRecorderAsync();
        await vm.ToggleAutostartAsync();

        Assert.Equal(1, control.CountOf(StartOp));
        Assert.Equal(0, control.CountOf(InstallOp));

        gate.Set();
        await first;

        Assert.False(vm.IsBusy);
        Assert.True(vm.CanStartRecorder);
        Assert.True(vm.CanToggleAutostart);
    }

    // 操作の失敗の知らせは，5 秒ごとの調べや，読み直しでは消えない
    [Fact]
    public async Task Message_AfterAFailedOperation_SurvivesTheChecks()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        control.InstallSucceeds = false;
        await vm.ToggleAutostartAsync();
        var message = Ja["viewer.settings.startup.install_failed"];
        Assert.Equal(message, vm.Message);

        await vm.TickAsync();
        Assert.Equal(message, vm.Message);

        await vm.RefreshAsync();
        Assert.Equal(message, vm.Message);

        await vm.ActivatedAsync();
        Assert.Equal(message, vm.Message);
    }

    // 知らせが消えるのは，次の操作を始めたとき．そのあと，また失敗すれば，また出る（今度は，その操作の知らせ）．成功すれば，出ないまま
    [Fact]
    public async Task Message_NextOperation_ClearsItAtTheStart()
    {
        var (vm, control) = Make(installed: false, running: false);
        await vm.RefreshAsync();
        control.InstallSucceeds = false;
        await vm.ToggleAutostartAsync();
        Assert.Equal(Ja["viewer.settings.startup.install_failed"], vm.Message);
        using var gate = new ManualResetEventSlim();
        control.HoldNext(InstallOp, gate);

        // 次の操作を始めたら，前の知らせは消える（門で止めている間，出ていない）
        var again = vm.ToggleAutostartAsync();
        WaitUntil(() => control.CountOf(InstallOp) == 2);
        Assert.Null(vm.Message);

        // また失敗したら，また出る
        gate.Set();
        await again;
        Assert.Equal(Ja["viewer.settings.startup.install_failed"], vm.Message);

        // 別の操作が失敗したら，その操作の知らせに替わる
        control.StartSucceeds = false;
        await vm.StartRecorderAsync();
        Assert.Equal(Ja["viewer.settings.startup.start_failed"], vm.Message);

        // 成功したら，消えたまま
        control.StartSucceeds = true;
        await vm.StartRecorderAsync();
        Assert.Null(vm.Message);
    }

    // 前の番の調べが終わっていなければ，その番は飛ばす．5 秒ごとの調べにも，節を選んだとき・前に出たときの調べにも効く（調べを重ねない）
    [Fact]
    public async Task Checks_WhilePreviousCheckRuns_AreSkipped()
    {
        var (vm, control) = Make(running: false);
        await vm.RefreshAsync();
        using var gate = new ManualResetEventSlim();
        control.HoldNext(RunningOp, gate);

        var first = vm.TickAsync();
        WaitUntil(() => control.CountOf(RunningOp) == 2);
        control.RecorderRunning = true;

        await vm.TickAsync();
        await vm.RefreshAsync();
        await vm.ActivatedAsync();

        Assert.Equal(2, control.CountOf(RunningOp));
        Assert.Equal(1, control.CountOf(ExeExistsOp));

        gate.Set();
        await first;

        // 止まっている間に決めた答え（動いていない）が出る．次の番は，また調べる
        Assert.False(vm.IsRecorderRunning);

        await vm.TickAsync();

        Assert.Equal(3, control.CountOf(RunningOp));
        Assert.True(vm.IsRecorderRunning);
    }

    // 操作の最中（登録・解除・起こしている間）の調べも，飛ばす．操作の窓口の呼び出しと重ねない
    [Fact]
    public async Task Checks_WhileAnOperationRuns_AreSkipped()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        control.ClearCalls();
        using var gate = new ManualResetEventSlim();
        control.HoldNext(InstallOp, gate);

        var toggle = vm.ToggleAutostartAsync();
        WaitUntil(() => control.CountOf(InstallOp) == 1);

        await vm.TickAsync();
        await vm.RefreshAsync();
        await vm.ActivatedAsync();

        Assert.Equal([InstallOp], control.Calls);

        gate.Set();
        await toggle;

        Assert.Equal([InstallOp, InstalledOp], control.Calls);
    }

    // 操作のあとの調べ直しは，飛ばさない．操作の前に始めた調べ（登録されていない，と読んで止まっている）の結果が，あとから届いても，出さない
    [Fact]
    public async Task ToggleAutostartAsync_WhileAnOlderCheckRuns_ShowsTheResultAfterTheOperation()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        using var gate = new ManualResetEventSlim();
        control.HoldNext(InstalledOp, gate);

        var older = vm.ActivatedAsync();
        WaitUntil(() => control.CountOf(InstalledOp) == 2);

        await vm.ToggleAutostartAsync();

        Assert.True(control.AutostartInstalled);
        Assert.Equal(3, control.CountOf(InstalledOp));
        Assert.True(vm.IsAutostartOn);
        Assert.False(vm.IsBusy);

        gate.Set();
        await older;

        Assert.True(vm.IsAutostartOn);
        Assert.True(vm.CanToggleAutostart);
        Assert.Null(vm.Message);
    }

    // 変わったものだけを通知する．画面は，これで見た目を替える．変わらなければ通知しない
    [Fact]
    public async Task Refresh_RaisesPropertyChangedOnlyForWhatChanged()
    {
        var (vm, _) = Make(installed: true, buildOutput: true, running: true);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.RefreshAsync();

        Assert.Contains(nameof(StartupSectionViewModel.IsAutostartOn), raised);
        Assert.Contains(nameof(StartupSectionViewModel.CanToggleAutostart), raised);
        Assert.Contains(nameof(StartupSectionViewModel.AutostartWarning), raised);
        Assert.Contains(nameof(StartupSectionViewModel.IsRecorderRunning), raised);
        Assert.Contains(nameof(StartupSectionViewModel.RecorderStateText), raised);
        Assert.DoesNotContain(nameof(StartupSectionViewModel.RecorderMissingNote), raised);
        Assert.DoesNotContain(nameof(StartupSectionViewModel.CanStartRecorder), raised);
        Assert.DoesNotContain(nameof(StartupSectionViewModel.Message), raised);
        Assert.DoesNotContain(nameof(StartupSectionViewModel.IsBusy), raised);

        raised.Clear();
        await vm.TickAsync();
        await vm.RefreshAsync();

        Assert.Empty(raised);
    }

    // 知らせ（Message）と，記録係の状態の文は，変わったら通知する（設定の画面の枠が，知らせを出す）
    [Fact]
    public async Task MessageAndState_Changed_RaisePropertyChanged()
    {
        var (vm, control) = Make(running: false);
        await vm.RefreshAsync();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        control.StartSucceeds = false;

        await vm.StartRecorderAsync();

        Assert.Contains(nameof(StartupSectionViewModel.Message), raised);
        Assert.Contains(nameof(StartupSectionViewModel.IsBusy), raised);

        raised.Clear();
        control.StartSucceeds = true;
        await vm.StartRecorderAsync();
        await vm.TickAsync();

        Assert.Contains(nameof(StartupSectionViewModel.Message), raised);
        Assert.Contains(nameof(StartupSectionViewModel.RecorderStateText), raised);
        Assert.Contains(nameof(StartupSectionViewModel.IsRecorderRunning), raised);
        Assert.Contains(nameof(StartupSectionViewModel.CanStartRecorder), raised);
    }

    // 窓口の呼び出しは，呼んだスレッド（画面のスレッド）の外で動く．値の書き換えと通知は，呼んだスレッドで行う（画面の結び付けのため）
    [Fact]
    public void Operations_RunOffTheCallingThread() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var (vm, control) = Make();
        var caller = Environment.CurrentManagedThreadId;
        var raisedOn = new List<int>();
        vm.PropertyChanged += (_, _) => raisedOn.Add(Environment.CurrentManagedThreadId);

        pump.RunUntil(vm.RefreshAsync());
        pump.RunUntil(vm.TickAsync());
        pump.RunUntil(vm.ToggleAutostartAsync());
        pump.RunUntil(vm.ToggleAutostartAsync());
        pump.RunUntil(vm.StartRecorderAsync());

        // 窓口の 7 つの操作（調べる 4 つ，入れる，切る，起こす）が，全部呼ばれている
        Assert.Equal(7, control.Calls.Distinct().Count());
        Assert.NotEmpty(control.ThreadIds);
        Assert.DoesNotContain(caller, control.ThreadIds);
        Assert.NotEmpty(raisedOn);
        Assert.All(raisedOn, thread => Assert.Equal(caller, thread));
    });

    // 命令（スイッチ，「記録を始める」）は，対応する処理を呼ぶだけ
    [Fact]
    public void Commands_Execute_CallTheMatchingOperations() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var (vm, control) = Make();
        pump.RunUntil(vm.RefreshAsync());

        vm.ToggleAutostartCommand.Execute(null);
        pump.RunUntil(() => !vm.IsBusy);
        Assert.True(control.AutostartInstalled);
        Assert.True(vm.IsAutostartOn);

        vm.ToggleAutostartCommand.Execute(null);
        pump.RunUntil(() => !vm.IsBusy);
        Assert.False(control.AutostartInstalled);
        Assert.False(vm.IsAutostartOn);

        vm.StartRecorderCommand.Execute(null);
        pump.RunUntil(() => !vm.IsBusy);
        Assert.Equal(1, control.CountOf(StartOp));
        Assert.True(control.RecorderRunning);
    });

    // 窓口が，想定していない例外を投げたら，握りつぶさず，その例外が外へ出る（登録できなかった知らせにはしない）．
    // 処理中の印と，押したあとの向きは，残らない．次の押しは受け付ける
    [Fact]
    public async Task ToggleAutostartAsync_ControlThrows_PropagatesAndTheNextPressIsAccepted()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        var failure = new InvalidOperationException("窓口の誤り");
        control.ThrowNext(InstallOp, failure);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.ToggleAutostartAsync());

        Assert.Same(failure, thrown);
        Assert.False(vm.IsBusy);
        Assert.False(vm.IsAutostartOn);
        Assert.True(vm.CanToggleAutostart);
        Assert.Null(vm.Message);

        await vm.ToggleAutostartAsync();

        Assert.True(vm.IsAutostartOn);
        Assert.Equal(2, control.CountOf(InstallOp));
    }

    // 登録はできたが，そのあとの調べ直しで窓口が例外を投げたら，その例外が外へ出る．登録はできている．
    // 処理中の印は戻り，次の番は，飛ばされずに調べて，登録した結果が出る（調べている印が残らない）
    [Fact]
    public async Task ToggleAutostartAsync_RecheckThrows_PropagatesAfterTheOperation()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        var failure = new InvalidOperationException("調べ直しの誤り");
        control.ThrowNext(InstalledOp, failure);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.ToggleAutostartAsync());

        Assert.Same(failure, thrown);
        Assert.True(control.AutostartInstalled);
        Assert.False(vm.IsBusy);
        Assert.False(vm.IsAutostartOn);
        Assert.Null(vm.Message);

        await vm.ActivatedAsync();

        Assert.True(vm.IsAutostartOn);
    }

    // 記録係を起こすとき，窓口が想定していない例外を投げたら，その例外が外へ出る．処理中の印は戻り，次の押しは受け付ける
    [Fact]
    public async Task StartRecorderAsync_ControlThrows_PropagatesAndTheNextPressIsAccepted()
    {
        var (vm, control) = Make(running: false);
        await vm.RefreshAsync();
        var failure = new InvalidOperationException("窓口の誤り");
        control.ThrowNext(StartOp, failure);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.StartRecorderAsync());

        Assert.Same(failure, thrown);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);
        Assert.True(vm.CanStartRecorder);

        await vm.StartRecorderAsync();

        Assert.Equal(2, control.CountOf(StartOp));
        Assert.Null(vm.Message);
    }

    // 調べで窓口が例外を投げたら，その例外が外へ出る．まだ 1 回も調べ終えていない．次の番は，飛ばされずに調べる
    [Fact]
    public async Task RefreshAsync_ControlThrows_PropagatesAndTheNextTurnChecks()
    {
        var (vm, control) = Make(installed: true, running: true);
        var failure = new InvalidOperationException("調べの誤り");
        control.ThrowNext(ExeExistsOp, failure);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.RefreshAsync());

        Assert.Same(failure, thrown);
        Assert.False(vm.CanToggleAutostart);
        Assert.False(vm.IsAutostartOn);

        await vm.RefreshAsync();

        Assert.True(vm.IsAutostartOn);
        Assert.True(vm.CanToggleAutostart);
    }

    // 5 秒ごとの調べで窓口が例外を投げても，同じ（例外が外へ出る．次の番は調べる）
    [Fact]
    public async Task TickAsync_ControlThrows_PropagatesAndTheNextTurnChecks()
    {
        var (vm, control) = Make(running: true);
        await vm.RefreshAsync();
        var failure = new InvalidOperationException("調べの誤り");
        control.ThrowNext(RunningOp, failure);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.TickAsync());

        Assert.Same(failure, thrown);
        Assert.True(vm.IsRecorderRunning);

        control.RecorderRunning = false;
        await vm.TickAsync();

        Assert.False(vm.IsRecorderRunning);
    }

    // ここから: 自動起動が登録されているかを，調べられなかったとき（Windows のプログラム（schtasks）を起こせない，時間内に終わらない，など．窓口が null を答える）．
    // 画面を落とさずに，読めなかった知らせ（いまある文言 viewer.settings.read_failed）を出す．

    // 節を選んだとき，自動起動を調べられなかったら: スイッチの向きと注意は，前に調べられたときのまま（押せる）．節の上に，読めなかった知らせを出す．
    // 記録係の状態は，調べられた分（動いているか）を，そのまま出す．次に調べられたら，知らせは消える
    [Fact]
    public async Task RefreshAsync_AutostartCheckFails_KeepsTheSwitchAndTells()
    {
        var (vm, control) = Make(installed: true, buildOutput: true, running: false);
        await vm.RefreshAsync();
        Assert.True(vm.IsAutostartOn);
        Assert.Null(vm.Message);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        control.AutostartCheckFails = true;
        control.RecorderRunning = true;

        await vm.RefreshAsync();

        Assert.True(vm.IsAutostartOn);
        Assert.True(vm.CanToggleAutostart);
        Assert.Equal(Ja["autostart.warning.build_output"], vm.AutostartWarning);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);
        Assert.Equal("設定を読めませんでした．ログを確かめてください．", vm.Message);
        Assert.True(vm.IsRecorderRunning);
        Assert.Equal("動いています", vm.RecorderStateText);
        Assert.False(vm.CanStartRecorder);
        Assert.False(vm.IsBusy);
        Assert.Contains(nameof(StartupSectionViewModel.Message), raised);

        control.AutostartCheckFails = false;
        await vm.RefreshAsync();

        Assert.True(vm.IsAutostartOn);
        Assert.Null(vm.Message);
    }

    // ウィンドウが前に出たときも，同じ．調べられなかった間に，登録が替わっていても，調べられるまで，前に調べられた向きのまま．調べられたら，直る
    [Fact]
    public async Task ActivatedAsync_AutostartCheckFails_KeepsTheSwitchAndTells()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        control.AutostartInstalled = true;
        control.AutostartCheckFails = true;

        await vm.ActivatedAsync();

        Assert.False(vm.IsAutostartOn);
        Assert.True(vm.CanToggleAutostart);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);

        control.AutostartCheckFails = false;
        await vm.ActivatedAsync();

        Assert.True(vm.IsAutostartOn);
        Assert.Null(vm.Message);
    }

    // 最初の調べで，自動起動を調べられなかったら: スイッチは切れていて，押せない（押しても，窓口に届かない）．読めなかった知らせが出る．
    // 調べられた分（exe，動いているか）は，そのまま出る（止まっていて，exe があるので，「記録を始める」は押せる）．
    // 次に調べられたら，スイッチの向きが決まり，押せて，知らせが消える
    [Fact]
    public async Task RefreshAsync_FirstCheckFails_SwitchIsOffAndDisabled()
    {
        var (vm, control) = Make(installed: true, buildOutput: true, running: false);
        control.AutostartCheckFails = true;

        await vm.RefreshAsync();

        Assert.False(vm.IsAutostartOn);
        Assert.False(vm.CanToggleAutostart);
        Assert.Null(vm.AutostartWarning);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);
        Assert.Equal("止まっています", vm.RecorderStateText);
        Assert.True(vm.CanStartRecorder);
        Assert.Null(vm.RecorderMissingNote);

        control.ClearCalls();
        await vm.ToggleAutostartAsync();

        Assert.Empty(control.Calls);
        Assert.False(vm.IsAutostartOn);

        control.AutostartCheckFails = false;
        await vm.RefreshAsync();

        Assert.True(vm.IsAutostartOn);
        Assert.True(vm.CanToggleAutostart);
        Assert.Equal(Ja["autostart.warning.build_output"], vm.AutostartWarning);
        Assert.Null(vm.Message);
    }

    // 最初の調べで自動起動を調べられず，exe もないとき: 「記録係が，画面と同じフォルダにありません」は，調べられた分なので出る．「記録を始める」は出さない
    [Fact]
    public async Task RefreshAsync_FirstCheckFails_ExeMissing_StillShowsTheMissingNote()
    {
        var (vm, control) = Make(exeExists: false);
        control.AutostartCheckFails = true;

        await vm.RefreshAsync();

        Assert.Equal(Ja["viewer.settings.startup.recorder_missing"], vm.RecorderMissingNote);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);
        Assert.False(vm.CanToggleAutostart);
        Assert.False(vm.CanStartRecorder);
    }

    // 5 秒ごとの調べは，自動起動を調べない．調べられなかった知らせは，次に調べられたとき（節を選んだとき，前に出たとき）まで，消えない
    [Fact]
    public async Task TickAsync_AfterAutostartCheckFailed_KeepsTheNoticeAndDoesNotCheckAutostart()
    {
        var (vm, control) = Make(installed: true);
        await vm.RefreshAsync();
        control.AutostartCheckFails = true;
        await vm.RefreshAsync();
        control.AutostartCheckFails = false;
        control.ClearCalls();

        await vm.TickAsync();

        Assert.Equal([RunningOp], control.Calls);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);
        Assert.True(vm.IsAutostartOn);
    }

    // 登録できて，そのあとの調べ直しが調べられなかったとき: 操作はできたので，スイッチは押したあとの向き（入っている）．注意も，その向きのとおり．
    // 読めなかった知らせが出る（操作は失敗していないので，登録できなかった知らせは出ない）．次に調べられたら，調べた状態になり，知らせは消える
    [Fact]
    public async Task ToggleAutostartAsync_RecheckFailsAfterSuccess_ShowsTheNewPosition()
    {
        var (vm, control) = Make(installed: false, buildOutput: true);
        await vm.RefreshAsync();
        control.AutostartCheckFails = true;

        await vm.ToggleAutostartAsync();

        Assert.True(control.AutostartInstalled);
        Assert.True(vm.IsAutostartOn);
        Assert.Equal(Ja["autostart.warning.build_output"], vm.AutostartWarning);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanToggleAutostart);

        control.AutostartCheckFails = false;
        await vm.RefreshAsync();

        Assert.True(vm.IsAutostartOn);
        Assert.Null(vm.Message);
    }

    // 解除できて，調べ直しが調べられなかったとき: 押したあとの向き（切れている）．注意は消える
    [Fact]
    public async Task ToggleAutostartAsync_UninstallRecheckFailsAfterSuccess_ShowsTheNewPosition()
    {
        var (vm, control) = Make(installed: true, buildOutput: true);
        await vm.RefreshAsync();
        Assert.NotNull(vm.AutostartWarning);
        control.AutostartCheckFails = true;

        await vm.ToggleAutostartAsync();

        Assert.False(control.AutostartInstalled);
        Assert.False(vm.IsAutostartOn);
        Assert.Null(vm.AutostartWarning);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);
        Assert.True(vm.CanToggleAutostart);
    }

    // 登録できず，調べ直しも調べられなかったとき: 前の向き（切れている）．登録できなかった知らせを出す（読めなかった知らせより先）．
    // 操作の失敗の知らせは，調べでは消えない（次に調べられても残る）
    [Fact]
    public async Task ToggleAutostartAsync_RecheckFailsAfterFailure_ShowsTheOldPositionAndTheOperationMessage()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        control.InstallSucceeds = false;
        control.AutostartCheckFails = true;

        await vm.ToggleAutostartAsync();

        Assert.False(control.AutostartInstalled);
        Assert.False(vm.IsAutostartOn);
        Assert.Equal(Ja["viewer.settings.startup.install_failed"], vm.Message);
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanToggleAutostart);

        control.AutostartCheckFails = false;
        await vm.RefreshAsync();

        Assert.False(vm.IsAutostartOn);
        Assert.Equal(Ja["viewer.settings.startup.install_failed"], vm.Message);
    }

    // 解除できず，調べ直しも調べられなかったとき: 前の向き（入っている）．解除できなかった知らせを出す
    [Fact]
    public async Task ToggleAutostartAsync_UninstallRecheckFailsAfterFailure_ShowsTheOldPositionAndTheOperationMessage()
    {
        var (vm, control) = Make(installed: true);
        await vm.RefreshAsync();
        control.UninstallSucceeds = false;
        control.AutostartCheckFails = true;

        await vm.ToggleAutostartAsync();

        Assert.True(control.AutostartInstalled);
        Assert.True(vm.IsAutostartOn);
        Assert.Equal(Ja["viewer.settings.startup.uninstall_failed"], vm.Message);
        Assert.True(vm.CanToggleAutostart);
    }

    // 知らせは 2 種類（操作の失敗，自動起動を調べられなかった）．両方あるときは，操作の失敗の知らせを出す．
    // 次の操作を始めて，操作の失敗の知らせが消えたとき，まだ調べられていなければ，読めなかった知らせが出る．次に調べられたら，消える
    [Fact]
    public async Task Message_OperationNoticeComesBeforeTheReadFailedNotice()
    {
        var (vm, control) = Make(installed: false);
        await vm.RefreshAsync();
        control.AutostartCheckFails = true;
        await vm.RefreshAsync();
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);

        control.InstallSucceeds = false;
        await vm.ToggleAutostartAsync();
        Assert.Equal(Ja["viewer.settings.startup.install_failed"], vm.Message);

        control.InstallSucceeds = true;
        using var gate = new ManualResetEventSlim();
        control.HoldNext(InstallOp, gate);
        var again = vm.ToggleAutostartAsync();
        WaitUntil(() => control.CountOf(InstallOp) == 2);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);

        gate.Set();
        await again;
        Assert.True(vm.IsAutostartOn);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);

        control.AutostartCheckFails = false;
        await vm.ActivatedAsync();

        Assert.True(vm.IsAutostartOn);
        Assert.Null(vm.Message);
    }
}
