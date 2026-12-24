using System.Windows;
using Microsoft.Win32;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 本物の窓（Microsoft.Win32 の <see cref="OpenFolderDialog"/>，<see cref="OpenFileDialog"/> と，<see cref="MessageBox"/>）．
/// 窓を出して，結果を返すだけ．窓は Windows のものをそのまま使う（テーマの色にはならない）．
/// 持ち主のウィンドウは，取れれば，アプリの主ウィンドウ．
/// 本物の窓を出すので，テストでは作らない（節の裏側のテストは，<see cref="ISettingsDialogs"/> の代役を使う）．
/// </summary>
public sealed class WindowsSettingsDialogs : ISettingsDialogs
{
    /// <summary>確認の窓の題．</summary>
    private const string Title = "PlayLedger";

    /// <inheritdoc />
    public string? PickFolder()
    {
        var dialog = new OpenFolderDialog();
        return Show(dialog) ? dialog.FolderName : null;
    }

    /// <inheritdoc />
    public string? PickExe(string filterLabel)
    {
        var dialog = new OpenFileDialog { Filter = $"{filterLabel} (*.exe)|*.exe" };
        return Show(dialog) ? dialog.FileName : null;
    }

    /// <inheritdoc />
    public bool Confirm(string message)
    {
        // 広すぎる場所を足す，自分で足した分が消える，という確認なので，押してしまっても取り返しがつくよう，既定のボタンは「いいえ」にする．
        var answer = Owner() is { } owner
            ? MessageBox.Show(owner, message, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(message, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        return answer == MessageBoxResult.Yes;
    }

    /// <summary>選ぶ窓を出す．選んだら true，取り消したら false．</summary>
    private static bool Show(CommonDialog dialog) =>
        (Owner() is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true;

    /// <summary>窓の持ち主にするウィンドウ（アプリの主ウィンドウ）．取れなければ null．</summary>
    private static Window? Owner() => Application.Current?.MainWindow;
}
