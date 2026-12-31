using System.Windows;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Localization;

namespace YuukaDev.PlayLedger.Viewer.Declare;

/// <summary>
/// 本物の確認の窓（<see cref="DeclareWindow"/>）を，主のウィンドウを持ち主にして，モーダルで出す．
/// 文言は，いま画面が使っているもの（<see cref="Texts.Current"/>）．
/// 本物の窓を出すので，テストでは作らない（裏側のテストは，<see cref="IDeclareDialog"/> の代役を使う）．
/// </summary>
public sealed class WindowsDeclareDialog : IDeclareDialog
{
    /// <inheritdoc />
    public TimeOnly? Ask(DeclareDialogRequest request)
    {
        var text = Texts.Current;
        var model = new DeclareWindowModel(request, text, new DisplayFormat(text));
        var window = new DeclareWindow(model);
        if (Application.Current?.MainWindow is { } owner && !ReferenceEquals(owner, window))
        {
            window.Owner = owner;
        }

        return window.ShowDialog() == true ? model.Departure : null;
    }
}
