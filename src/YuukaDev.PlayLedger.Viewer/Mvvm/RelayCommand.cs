using System.Windows.Input;

namespace YuukaDev.PlayLedger.Viewer.Mvvm;

/// <summary>ボタンなどに結び付ける命令．実行する処理と，実行できる条件を渡して作る．</summary>
/// <param name="execute">実行する処理．</param>
/// <param name="canExecute">実行できる条件．省略すると，いつでも実行できる．</param>
public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

    /// <inheritdoc />
    public void Execute(object? parameter) => execute();

    /// <summary>実行できるかどうかが変わったことを，結び付け先（ボタンなど）に伝える．</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
