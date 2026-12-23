using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ObservableObjectTests
{
    /// <summary>テスト用の派生クラス．<c>Set</c> を呼ぶプロパティを 1 つだけ持つ．</summary>
    private sealed class Sample : ObservableObject
    {
        private int _value;

        public int Value
        {
            get => _value;
            set => LastSetResult = Set(ref _value, value);
        }

        /// <summary>直前の <c>Set</c> の戻り値．</summary>
        public bool LastSetResult { get; private set; }
    }

    // 新しい値を入れると，プロパティの名前つきで 1 回だけ通知し，true を返す
    [Fact]
    public void Set_NewValue_RaisesOnceWithThePropertyNameAndReturnsTrue()
    {
        var sample = new Sample();
        var raised = new List<(object? Sender, string? Name)>();
        sample.PropertyChanged += (sender, e) => raised.Add((sender, e.PropertyName));

        sample.Value = 5;

        var (raisedBy, name) = Assert.Single(raised);
        Assert.Same(sample, raisedBy);
        Assert.Equal("Value", name);
        Assert.True(sample.LastSetResult);
        Assert.Equal(5, sample.Value);
    }

    // 同じ値を入れても通知せず，false を返す
    [Fact]
    public void Set_SameValue_DoesNotRaiseAndReturnsFalse()
    {
        var sample = new Sample { Value = 5 };
        var raised = 0;
        sample.PropertyChanged += (_, _) => raised++;

        sample.Value = 5;

        Assert.Equal(0, raised);
        Assert.False(sample.LastSetResult);
    }
}
