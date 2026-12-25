using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using YuukaDev.PlayLedger.Viewer.Settings;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 一覧を閉じたままの選ぶ部品（<c>ComboBox</c>）で，選びを替えない仕組み（<see cref="ClosedChoiceGuard"/>）の決まり．
/// 見た目を当てず，画面に載せていない，素の <c>ComboBox</c> で確かめる（見た目がなければ，一覧を出す窓はできないので，本物の窓は出ない）．
/// 画面に載せていない <c>ComboBox</c> は，<c>IsDropDownOpen</c> を真にできない（WPF が，画面に載るまで偽へ戻す）ので，
/// 「開いているか」と「開く」は，仕組みの受け口を差し替えて確かめる．
/// </summary>
public sealed class ClosedChoiceGuardTests
{
    /// <summary>仕組みを付けた選ぶ部品（項目 3 つ）と，それを入れた親．仕組みの受け口（修飾キー，開いているか，開く）は，代役にする．</summary>
    private sealed class Scene
    {
        public Scene(int selectedIndex = -1)
        {
            Box = new ComboBox { ItemsSource = new[] { "a", "b", "c" }, SelectedIndex = selectedIndex };
            Panel = new StackPanel { Children = { Box } };
            ClosedChoiceGuard.SetKeepsChoiceWhileClosed(Box, true);
            var guard = ClosedChoiceGuard.Of(Box);
            Assert.NotNull(guard);
            guard.ModifiersOf = _ => Modifiers;
            guard.IsOpen = () => IsOpen;
            guard.Open = () => OpenCalls++;
            Panel.MouseWheel += (_, e) => WheelsAtParent.Add(e.Delta);
        }

        /// <summary>仕組みを付けた選ぶ部品．</summary>
        public ComboBox Box { get; }

        /// <summary>選ぶ部品の親（ホイールの知らせを，受け取る所）．</summary>
        public StackPanel Panel { get; }

        /// <summary>押している修飾キー（代役が答える）．</summary>
        public ModifierKeys Modifiers { get; set; }

        /// <summary>一覧が開いているか（代役が答える）．</summary>
        public bool IsOpen { get; set; }

        /// <summary>一覧を開くよう頼まれた回数．</summary>
        public int OpenCalls { get; private set; }

        /// <summary>親に届いたホイールの知らせの，向きと量（<c>Delta</c>）．届いた順．</summary>
        public List<int> WheelsAtParent { get; } = [];
    }

    /// <summary>選ぶ部品に，ホイールの知らせ（<c>PreviewMouseWheel</c>）を送る．</summary>
    private static MouseWheelEventArgs Wheel(ComboBox box, int delta)
    {
        var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
        box.RaiseEvent(args);
        return args;
    }

    // 閉じていて，修飾キーを押していないとき，矢印，Home，End，PageUp，PageDown は，一覧を開くだけにする
    [Theory]
    [InlineData(Key.Up)]
    [InlineData(Key.Down)]
    [InlineData(Key.Left)]
    [InlineData(Key.Right)]
    [InlineData(Key.Home)]
    [InlineData(Key.End)]
    [InlineData(Key.PageUp)]
    [InlineData(Key.PageDown)]
    public void ActionFor_ClosedAndNoModifier_OpensTheList(Key key) =>
        Assert.Equal(ClosedChoiceGuard.KeyAction.Open, ClosedChoiceGuard.ActionFor(key, ModifierKeys.None, isOpen: false));

    // 同じキーでも，開いているときは，修飾キーがあってもなくても，触らない（一覧の中を動くのは，WPF の標準のまま）
    [Theory]
    [InlineData(Key.Up, ModifierKeys.None)]
    [InlineData(Key.Down, ModifierKeys.None)]
    [InlineData(Key.Down, ModifierKeys.Shift)]
    [InlineData(Key.Left, ModifierKeys.None)]
    [InlineData(Key.Right, ModifierKeys.None)]
    [InlineData(Key.Home, ModifierKeys.None)]
    [InlineData(Key.End, ModifierKeys.None)]
    [InlineData(Key.PageUp, ModifierKeys.None)]
    [InlineData(Key.PageDown, ModifierKeys.None)]
    public void ActionFor_WhileOpen_LeavesTheKeyToWpf(Key key, ModifierKeys modifiers) =>
        Assert.Equal(ClosedChoiceGuard.KeyAction.LeaveToWpf, ClosedChoiceGuard.ActionFor(key, modifiers, isOpen: true));

    // Alt を押しているときは，触らない（Alt+↑↓ は，WPF の標準で，一覧を開く・閉じる）
    [Theory]
    [InlineData(Key.Up, ModifierKeys.Alt)]
    [InlineData(Key.Down, ModifierKeys.Alt)]
    [InlineData(Key.Down, ModifierKeys.Alt | ModifierKeys.Shift)]
    [InlineData(Key.Left, ModifierKeys.Alt)]
    [InlineData(Key.Home, ModifierKeys.Alt)]
    [InlineData(Key.System, ModifierKeys.Alt)]
    public void ActionFor_WithAlt_LeavesTheKeyToWpf(Key key, ModifierKeys modifiers) =>
        Assert.Equal(ClosedChoiceGuard.KeyAction.LeaveToWpf, ClosedChoiceGuard.ActionFor(key, modifiers, isOpen: false));

    // 上に挙げていないキーと，日本語入力が処理しているキーは，触らない
    [Theory]
    [InlineData(Key.Tab)]
    [InlineData(Key.Enter)]
    [InlineData(Key.Escape)]
    [InlineData(Key.F4)]
    [InlineData(Key.Space)]
    [InlineData(Key.A)]
    [InlineData(Key.D1)]
    [InlineData(Key.ImeProcessed)]
    [InlineData(Key.None)]
    public void ActionFor_OtherKeys_LeavesTheKeyToWpf(Key key) =>
        Assert.Equal(ClosedChoiceGuard.KeyAction.LeaveToWpf, ClosedChoiceGuard.ActionFor(key, ModifierKeys.None, isOpen: false));

    // Alt ではない修飾キー（Shift，Ctrl，Windows）を押していると，WPF の標準は，閉じたままでも選びを替える（WPF は Alt しか見ない）ので，
    // 何もせずに，処理したことにする（一覧も開かない）
    [Theory]
    [InlineData(Key.Down, ModifierKeys.Shift)]
    [InlineData(Key.Up, ModifierKeys.Control)]
    [InlineData(Key.Home, ModifierKeys.Control | ModifierKeys.Shift)]
    [InlineData(Key.End, ModifierKeys.Windows)]
    [InlineData(Key.Right, ModifierKeys.Shift)]
    public void ActionFor_WithShiftCtrlOrWindows_OnlySwallowsTheKey(Key key, ModifierKeys modifiers) =>
        Assert.Equal(ClosedChoiceGuard.KeyAction.Swallow, ClosedChoiceGuard.ActionFor(key, modifiers, isOpen: false));

    // 閉じているとき，↓ を押すと，選びは替わらず，一覧を開くだけになる（知らせは，処理したことになる）．選んでいない部品でも，1 つ目を選んでいる部品でも
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void Down_WhileClosed_OpensTheListAndKeepsTheChoice(int selectedIndex) => Sta.Run(() =>
    {
        var scene = new Scene(selectedIndex);

        var key = PressKeyThroughPreview(scene.Box, Key.Down);

        Assert.True(key.Handled);
        Assert.Equal(1, scene.OpenCalls);
        Assert.Equal(selectedIndex, scene.Box.SelectedIndex);
    });

    // Shift を押しながらの ↓ は，処理したことにするだけで，一覧も開かず，選びも替えない
    [Fact]
    public void ShiftDown_WhileClosed_KeepsTheChoiceWithoutOpening() => Sta.Run(() =>
    {
        var scene = new Scene(selectedIndex: 0) { Modifiers = ModifierKeys.Shift };

        var key = PressKeyThroughPreview(scene.Box, Key.Down);

        Assert.True(key.Handled);
        Assert.Equal(0, scene.OpenCalls);
        Assert.Equal(0, scene.Box.SelectedIndex);
    });

    // 開いているときは，キーに触らない（処理したことにせず，開くよう頼みもしない）
    [Fact]
    public void Down_WhileOpen_IsLeftToWpf() => Sta.Run(() =>
    {
        var scene = new Scene(selectedIndex: 0) { IsOpen = true };

        var key = PressPreviewKey(scene.Box, Key.Down);

        Assert.False(key.Handled);
        Assert.Equal(0, scene.OpenCalls);
    });

    // 閉じているときのホイールは，選びを替えず（知らせは処理したことにする），同じ向き（Delta）の知らせを，親へ渡す
    [Theory]
    [InlineData(120)]
    [InlineData(-120)]
    public void Wheel_WhileClosed_IsPassedToTheParent(int delta) => Sta.Run(() =>
    {
        var scene = new Scene(selectedIndex: 1);

        var wheel = Wheel(scene.Box, delta);

        Assert.True(wheel.Handled);
        Assert.Equal([delta], scene.WheelsAtParent);
        Assert.Equal(1, scene.Box.SelectedIndex);
    });

    // 開いているときのホイールには，触らない（一覧のスクロール）．親へも渡さない
    [Fact]
    public void Wheel_WhileOpen_IsLeftToWpf() => Sta.Run(() =>
    {
        var scene = new Scene(selectedIndex: 1) { IsOpen = true };

        var wheel = Wheel(scene.Box, -120);

        Assert.False(wheel.Handled);
        Assert.Empty(scene.WheelsAtParent);
    });

    // 差し替えていない（本物の）受け口は，開いていないと読み，↓ で一覧を開こうとする．
    // 画面に載っていないので，WPF が偽へ戻す（強制された値になる）が，開こうとしたことは分かる．確かめたあと，偽へ戻して，開く予約を取り消す
    [Fact]
    public void Down_WithTheRealHooks_AsksTheBoxToOpen() => Sta.Run(() =>
    {
        var box = new ComboBox { ItemsSource = new[] { "a", "b", "c" }, SelectedIndex = 0 };
        ClosedChoiceGuard.SetKeepsChoiceWhileClosed(box, true);
        var guard = ClosedChoiceGuard.Of(box)!;
        guard.ModifiersOf = _ => ModifierKeys.None;
        Assert.False(DependencyPropertyHelper.GetValueSource(box, ComboBox.IsDropDownOpenProperty).IsCoerced);

        var key = PressKeyThroughPreview(box, Key.Down);

        Assert.True(key.Handled);
        Assert.True(DependencyPropertyHelper.GetValueSource(box, ComboBox.IsDropDownOpenProperty).IsCoerced);
        Assert.False(box.IsDropDownOpen);
        Assert.Equal(0, box.SelectedIndex);
        box.IsDropDownOpen = false;
    });

    // 仕組みを外すと，WPF の標準の動きに戻る（閉じたままの ↓ で，次の項目を選ぶ）
    [Fact]
    public void KeepsChoiceWhileClosed_SetToFalse_StopsGuarding() => Sta.Run(() =>
    {
        var scene = new Scene(selectedIndex: 0);

        ClosedChoiceGuard.SetKeepsChoiceWhileClosed(scene.Box, false);

        Assert.False(ClosedChoiceGuard.GetKeepsChoiceWhileClosed(scene.Box));
        Assert.Null(ClosedChoiceGuard.Of(scene.Box));
        PressKeyThroughPreview(scene.Box, Key.Down);
        Assert.Equal(1, scene.Box.SelectedIndex);
        Assert.False(Wheel(scene.Box, -120).Handled);
    });

    // 付けられるのは，選ぶ部品（ComboBox）だけ．そうでないものに付けたら，付けた時点で知らせる
    [Fact]
    public void KeepsChoiceWhileClosed_OnSomethingThatIsNotAComboBox_Throws() => Sta.Run(() =>
        Assert.Throws<ArgumentException>(() => ClosedChoiceGuard.SetKeepsChoiceWhileClosed(new Run("x"), true)));
}
