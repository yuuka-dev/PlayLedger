using System.Windows;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ScreenTemplateSelectorTests
{
    private class BaseScreen;

    private sealed class DerivedScreen : BaseScreen;

    private sealed class UnknownScreen;

    // 裏側の型に当ててある DataTemplate を返す．基になる型に当ててあるものも探す．
    // 当ててない型，object，文字，null は null を返す（WPF のふつうの当て方に任せる．object は DataTemplateKey が受け付けないので，探さない）
    [Fact]
    public void SelectTemplate_FindsTheTemplateOfTheTypeOrItsBaseType() => Sta.Run(() =>
    {
        var forBase = new DataTemplate();
        var forDerived = new DataTemplate();
        var container = new FrameworkElement();
        container.Resources.Add(new DataTemplateKey(typeof(BaseScreen)), forBase);
        var selector = new ScreenTemplateSelector();

        Assert.Same(forBase, selector.SelectTemplate(new BaseScreen(), container));
        Assert.Same(forBase, selector.SelectTemplate(new DerivedScreen(), container));

        container.Resources.Add(new DataTemplateKey(typeof(DerivedScreen)), forDerived);
        Assert.Same(forDerived, selector.SelectTemplate(new DerivedScreen(), container));
        Assert.Same(forBase, selector.SelectTemplate(new BaseScreen(), container));

        Assert.Null(selector.SelectTemplate(new UnknownScreen(), container));
        Assert.Null(selector.SelectTemplate(new object(), container));
        Assert.Null(selector.SelectTemplate("text", container));
        Assert.Null(selector.SelectTemplate(null, container));
    });

    // 部品でないもの（リソースを探せない）が container のときも，null を返す
    [Fact]
    public void SelectTemplate_ContainerWithoutResources_ReturnsNull() => Sta.Run(() =>
        Assert.Null(new ScreenTemplateSelector().SelectTemplate(new BaseScreen(), new DependencyObjectStub())));

    /// <summary>リソースを持たない <see cref="DependencyObject"/>（<see cref="FrameworkElement"/> ではないもの）．</summary>
    private sealed class DependencyObjectStub : DependencyObject;
}
