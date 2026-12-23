using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace YuukaDev.PlayLedger.Viewer.Mvvm;

/// <summary>値が変わったことを画面（結び付け先）に伝える，画面の裏側の部品の元．</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>値を入れ替える．値が変わったときだけ，変更を通知する．</summary>
    /// <param name="field">値を持っている変数．</param>
    /// <param name="value">新しい値．</param>
    /// <param name="name">通知するプロパティの名前．省略すると，呼び出したプロパティの名前になる．</param>
    /// <returns>値が変わって通知したとき true．同じ値だったとき false．</returns>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(name);
        return true;
    }

    /// <summary>プロパティが変わったことを通知する．</summary>
    /// <param name="name">通知するプロパティの名前．省略すると，呼び出したプロパティの名前になる．</param>
    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
