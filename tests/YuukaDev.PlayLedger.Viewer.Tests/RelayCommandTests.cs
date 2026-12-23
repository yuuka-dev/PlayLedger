using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class RelayCommandTests
{
    // 条件を渡さなければ，いつでも実行できる
    [Fact]
    public void CanExecute_WithoutACondition_IsTrue() =>
        Assert.True(new RelayCommand(() => { }).CanExecute(null));

    // 条件を渡したら，その関数の結果になる（呼ぶたびに調べ直す）
    [Fact]
    public void CanExecute_WithACondition_IsItsResult()
    {
        var allowed = false;
        var command = new RelayCommand(() => { }, () => allowed);

        Assert.False(command.CanExecute(null));
        allowed = true;
        Assert.True(command.CanExecute(null));
    }

    // 実行できるかどうかが変わったと伝えると，CanExecuteChanged が 1 回上がる
    [Fact]
    public void RaiseCanExecuteChanged_RaisesTheEvent()
    {
        var command = new RelayCommand(() => { });
        var raised = new List<object?>();
        command.CanExecuteChanged += (sender, _) => raised.Add(sender);

        command.RaiseCanExecuteChanged();

        Assert.Same(command, Assert.Single(raised));
    }

    // 実行すると，渡した処理が 1 回呼ばれる
    [Fact]
    public void Execute_CallsTheAction()
    {
        var called = 0;
        new RelayCommand(() => called++).Execute(null);

        Assert.Equal(1, called);
    }
}
