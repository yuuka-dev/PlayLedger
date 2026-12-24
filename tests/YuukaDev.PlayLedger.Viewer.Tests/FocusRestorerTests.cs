using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using YuukaDev.PlayLedger.Viewer.Settings;
using static YuukaDev.PlayLedger.Viewer.Tests.VisualTree;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// フォーカスを戻す仕組み（<see cref="FocusRestorer"/>）の決まり．
/// ウィンドウを出さないテストでは，本物のキーボードのフォーカスが入らないので，
/// 「いまフォーカスを持っている部品を答える所」と「フォーカスを入れる所」を，代役に差し替えて確かめる．
/// </summary>
public sealed class FocusRestorerTests
{
    /// <summary>入れ物（中に入力欄とボタン）と，入れ物の外のボタン．フォーカスを答える所と入れる所は，代役．</summary>
    private sealed class Scene
    {
        public Scene()
        {
            Box = new TextBox();
            Add = new Button();
            Container = new Grid { Children = { Box, Add } };
            Outside = new Button();
            Root = new StackPanel { Children = { Container, Outside } };

            FocusRestorer.SetRestoresFocus(Container, true);
            Restorer = FocusRestorer.Of(Container)!;
            Restorer.FocusedElement = () => Focused;
            Restorer.Focus = element =>
            {
                Restored.Add(element);
                return true;
            };
        }

        /// <summary>入れ物の中の入力欄．</summary>
        public TextBox Box { get; }

        /// <summary>入れ物の中のボタン．</summary>
        public Button Add { get; }

        /// <summary>フォーカスを戻す仕組みを付けた入れ物．</summary>
        public Grid Container { get; }

        /// <summary>入れ物の外のボタン．</summary>
        public Button Outside { get; }

        /// <summary>入れ物と，外のボタンを入れる親（入れ物が，木の中にある状態にするため）．</summary>
        public StackPanel Root { get; }

        /// <summary>入れ物に付いた，フォーカスを戻す仕組み．</summary>
        public FocusRestorer Restorer { get; }

        /// <summary>いま，キーボードのフォーカスを持っている部品（代役が答える）．</summary>
        public IInputElement? Focused { get; set; }

        /// <summary>フォーカスを入れるよう頼まれた部品．頼まれた順．</summary>
        public List<IInputElement> Restored { get; } = [];

        /// <summary>入れ物を，押せなくして，押せるように戻す．戻すとき，フォーカスを戻す頼み（あとで頼まれる）も，済ませる．</summary>
        public void DisableThenEnable()
        {
            Container.IsEnabled = false;
            Container.IsEnabled = true;
            FlushInput();
        }
    }

    // 入れ物が押せなくなるとき，その中でフォーカスを持っていた部品を覚え，押せるように戻ったら，その部品へフォーカスを戻す．
    // 戻すのは，押せるように戻った直後ではなく，あとで（中の部品が押せる状態に直ってから）
    [Fact]
    public void Restore_FocusWasInsideTheContainer_ReturnsItAfterTheContainerWorksAgain() => Sta.Run(() =>
    {
        var scene = new Scene();
        scene.Focused = scene.Box;

        scene.Container.IsEnabled = false;
        Assert.Same(scene.Box, scene.Restorer.Remembered);
        Assert.Empty(scene.Restored);

        scene.Container.IsEnabled = true;
        Assert.Empty(scene.Restored);
        FlushInput();

        Assert.Same(scene.Box, Assert.Single(scene.Restored));
    });

    // 入れ物の中のどの部品でも，フォーカスを持っていたものを戻す（入力欄でも，ボタンでも）．続けて何回でも戻せる．
    // 戻したあと，どこにもフォーカスがなければ，何も覚えない．別の部品にフォーカスがあれば，その部品を覚える
    [Fact]
    public void Restore_RepeatedCycles_ReturnsWhateverHadTheFocusEachTime() => Sta.Run(() =>
    {
        var scene = new Scene();

        scene.Focused = scene.Box;
        scene.DisableThenEnable();
        Assert.Equal<IInputElement>([scene.Box], scene.Restored);

        scene.Focused = null;
        scene.Container.IsEnabled = false;
        Assert.Null(scene.Restorer.Remembered);
        scene.Container.IsEnabled = true;
        FlushInput();
        Assert.Equal<IInputElement>([scene.Box], scene.Restored);

        scene.Focused = scene.Add;
        scene.DisableThenEnable();
        Assert.Equal<IInputElement>([scene.Box, scene.Add], scene.Restored);
    });

    // 覚えた部品が，もう入れ物の中にないとき（行の「削除」を押して，行が消えた）は，戻さない
    [Fact]
    public void Restore_RememberedElementIsGone_DoesNothing() => Sta.Run(() =>
    {
        var scene = new Scene();
        scene.Focused = scene.Box;

        scene.Container.IsEnabled = false;
        scene.Container.Children.Remove(scene.Box);
        scene.Container.IsEnabled = true;
        FlushInput();

        Assert.Empty(scene.Restored);
    });

    // 入れ物の外の部品にフォーカスがあったときは，覚えない（入れ物とは関わりのないフォーカスを，奪わない）
    [Fact]
    public void Restore_FocusWasOutsideTheContainer_DoesNotRememberIt() => Sta.Run(() =>
    {
        var scene = new Scene();
        scene.Focused = scene.Outside;

        scene.Container.IsEnabled = false;
        Assert.Null(scene.Restorer.Remembered);
        scene.Container.IsEnabled = true;
        FlushInput();

        Assert.Empty(scene.Restored);
    });

    // どこにもフォーカスがなかったときは，何も覚えず，何も戻さない
    [Fact]
    public void Restore_NothingHadTheFocus_DoesNothing() => Sta.Run(() =>
    {
        var scene = new Scene();

        scene.Container.IsEnabled = false;
        Assert.Null(scene.Restorer.Remembered);
        scene.Container.IsEnabled = true;
        FlushInput();

        Assert.Empty(scene.Restored);
    });

    // 覚えた部品が，戻すときには，見えない（隠した，畳んだ）か，それだけ押せないなら，戻さない（入れ物ごと畳んだときも）
    [Theory]
    [InlineData("Hidden")]
    [InlineData("Collapsed")]
    [InlineData("Disabled")]
    [InlineData("ContainerCollapsed")]
    public void Restore_RememberedElementCannotTakeTheFocusNow_DoesNothing(string change) => Sta.Run(() =>
    {
        var scene = new Scene();
        scene.Focused = scene.Box;
        scene.Container.IsEnabled = false;

        switch (change)
        {
            case "Hidden":
                scene.Box.Visibility = Visibility.Hidden;
                break;
            case "Collapsed":
                scene.Box.Visibility = Visibility.Collapsed;
                break;
            case "Disabled":
                scene.Box.IsEnabled = false;
                break;
            default:
                scene.Container.Visibility = Visibility.Collapsed;
                break;
        }

        scene.Container.IsEnabled = true;
        FlushInput();

        Assert.Empty(scene.Restored);
    });

    // 添付プロパティを偽に戻すと，見張りをやめる（押せなくして戻しても，何も覚えず，何も戻さない）
    [Fact]
    public void RestoresFocus_SetToFalse_StopsWatching() => Sta.Run(() =>
    {
        var scene = new Scene();
        scene.Focused = scene.Box;

        FocusRestorer.SetRestoresFocus(scene.Container, false);
        scene.DisableThenEnable();

        Assert.False(FocusRestorer.GetRestoresFocus(scene.Container));
        Assert.Null(FocusRestorer.Of(scene.Container));
        Assert.Empty(scene.Restored);
    });

    // 差し替えていない（本物の）受け口でも，ウィンドウがなければ，何も起きずに動く（本物のフォーカスは入らない．例外も出ない）
    [Fact]
    public void Restore_WithTheRealHooksAndNoWindow_DoesNotThrow() => Sta.Run(() =>
    {
        var container = new Grid { Children = { new TextBox() } };
        FocusRestorer.SetRestoresFocus(container, true);

        container.IsEnabled = false;
        container.IsEnabled = true;
        FlushInput();

        Assert.True(FocusRestorer.GetRestoresFocus(container));
    });

    // 入れ物にできるのは，部品（UIElement）だけ．そうでないものに付けたら，付けた時点で知らせる
    [Fact]
    public void RestoresFocus_OnSomethingThatIsNotAnElement_Throws() => Sta.Run(() =>
        Assert.Throws<ArgumentException>(() => FocusRestorer.SetRestoresFocus(new Run("x"), true)));
}
