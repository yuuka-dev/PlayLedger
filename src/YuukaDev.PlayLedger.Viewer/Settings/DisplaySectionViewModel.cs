using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Mvvm;
using YuukaDev.PlayLedger.Viewer.Themes;
using LanguageIds = YuukaDev.PlayLedger.Core.Localization.Languages;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 言語かテーマを替えて画面を作り直したあと，表示の節の画面が，フォーカスを入れる先．
/// キーボードで選んだとき，作り直しで，操作していた部品が新しい部品に替わり，フォーカスが外れる．これを防ぐため，
/// 作り直した画面が，読み込まれたときに，同じ種類の部品へフォーカスを入れる．
/// </summary>
public enum DisplayFocus
{
    /// <summary>どこへも入れない（最初の組み立て．作り直しではない）．</summary>
    None,

    /// <summary>言語を選ぶ部品へ入れる（言語を替えて作り直したあと）．</summary>
    Language,

    /// <summary>選ばれているテーマのボタンへ入れる（テーマを替えて作り直したあと）．</summary>
    Theme,
}

/// <summary>言語の選択肢．名前は，その言語自身の書き方．</summary>
/// <param name="Id">設定に保存する言語の ID．</param>
/// <param name="Name">選択肢に出す名前．表示している言語に関わらず，その言語自身の書き方．</param>
public sealed record LanguageChoice(string Id, string Name);

/// <summary>テーマの選択肢．選ばれているかどうかが変わったら，通知する．</summary>
public sealed class ThemeChoice : ObservableObject
{
    private bool _isSelected;

    /// <summary>作る．並べるのは <see cref="DisplaySectionViewModel"/>．</summary>
    /// <param name="id">設定に保存するテーマの ID．</param>
    /// <param name="name">ボタンに出す名前．</param>
    /// <param name="isSelected">最初に選ばれているか．</param>
    /// <param name="select">このテーマを選ぶ処理（<see cref="DisplaySectionViewModel.SelectThemeAsync"/>）．</param>
    internal ThemeChoice(string id, string name, bool isSelected, Func<string, Task> select)
    {
        Id = id;
        Name = name;
        _isSelected = isSelected;

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す
        // （画面全体の，未処理の例外の扱いに任せる．DayViewModel のコマンドと同じ書き方）．
        SelectCommand = new RelayCommand(async () => await select(id));
    }

    /// <summary>設定に保存するテーマの ID．</summary>
    public string Id { get; }

    /// <summary>ボタンに出す名前．表示している言語で出す．</summary>
    public string Name { get; }

    /// <summary>
    /// 選ばれているか．変わったら通知する．
    /// 効いているテーマが選ばれている．保存している間は，選んだテーマ（まだ効いていない）が選ばれた状態になり，
    /// 保存できなければ，効いているテーマに戻る．
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        internal set => Set(ref _isSelected, value);
    }

    /// <summary>このテーマを選ぶ．<see cref="DisplaySectionViewModel.SelectThemeAsync"/> を呼ぶ．</summary>
    public RelayCommand SelectCommand { get; }
}

/// <summary>
/// 「表示」の節の裏側．言語かテーマを選んだら，保存してから，その場で効かせる（設計書 5.6，5.7）．
/// 保存できなければ，効かせず，選択を効いているものへ戻して，知らせる．
/// UI のスレッドから使う．別のスレッドで動くのは，保存だけ（画面を止めないため）．
/// 値の書き換えと通知（保存している間であることと，選んだものを見せることも含む）と，効かせるのは，
/// 保存の前も後も，呼んだ側の文脈（UI のスレッド）で行う．
/// 保存できなかったときの知らせ（<see cref="Message"/>）は，設定の画面の枠が，節の上に出す（<see cref="ISectionMessage"/>）．
/// 保存できたあとは，画面が作り直されて，この裏側は捨てられる．作り直すときに表示の節を見ていれば，新しい裏側は，操作していた部品へフォーカスを戻す頼み（<see cref="Focus"/>）を持つ．
/// </summary>
public sealed class DisplaySectionViewModel : ObservableObject, ISectionMessage
{
    /// <summary>その言語自身の名前の，文言のキー．</summary>
    private const string LanguageNameKey = "language.name";

    private readonly IDisplaySettingsStore _store;
    private readonly IAppearanceSwitcher _switcher;
    private readonly Localizer _text;

    private LanguageChoice _selectedLanguage;
    private bool _isBusy;
    private string? _message;

    /// <summary>作る．効いている言語とテーマ（<paramref name="switcher"/> が持つもの）を，選ばれた状態にする．知らない ID は，既定（日本語，ダーク）として出す．</summary>
    /// <param name="store">表示の設定の保存先．</param>
    /// <param name="switcher">言語とテーマを，その場で効かせる役．</param>
    /// <param name="text">画面に出す文言（テーマの名前と，保存できなかったときの知らせ）．</param>
    /// <param name="focus">画面が読み込まれたときに，フォーカスを入れる先．言語かテーマを替えて作り直したときだけ指定する．</param>
    public DisplaySectionViewModel(IDisplaySettingsStore store, IAppearanceSwitcher switcher, Localizer text, DisplayFocus focus = DisplayFocus.None)
    {
        _store = store;
        _switcher = switcher;
        _text = text;
        Focus = focus;

        // 言語の名前は，表示している言語に関わらず，その言語自身の書き方で引く．
        Languages = [.. LanguageIds.All.Select(id => new LanguageChoice(id, Localizer.Load(id)[LanguageNameKey]))];
        _selectedLanguage = LanguageInEffect();

        var themeInEffect = ThemeInEffect();
        Themes = [.. ThemeLoader.All.Select(theme => new ThemeChoice(theme.Id, text[theme.NameKey], theme.Id == themeInEffect, SelectThemeAsync))];
    }

    /// <summary>
    /// 画面を読み込んだときに，フォーカスを入れる先．言語かテーマを替えて作り直した直後だけ，<see cref="DisplayFocus.None"/> 以外．
    /// 画面が受け取ったあと（<see cref="TakeFocus"/>）は <see cref="DisplayFocus.None"/> に戻る（フォーカスを入れるのは，1 回だけ）．
    /// 画面の部品へ結び付けないので，変わっても通知しない．
    /// </summary>
    public DisplayFocus Focus { get; private set; }

    /// <summary>言語の選択肢．設定の画面に出す順．</summary>
    public IReadOnlyList<LanguageChoice> Languages { get; }

    /// <summary>
    /// 選んでいる言語．入れると，<see cref="SelectLanguageAsync"/> が走る．
    /// null（選択が外れたとき）は受け付けない（無視する）．
    /// </summary>
    public LanguageChoice SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            if (value is not null)
            {
                Forward(SelectLanguageAsync(value.Id));
            }
        }
    }

    /// <summary>テーマの選択肢．設定の画面に出す順．</summary>
    public IReadOnlyList<ThemeChoice> Themes { get; }

    /// <summary>保存している間は真．その間，選ぶ部品は押せない．</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    /// <summary>保存できなかったときの知らせ．なければ null．次の選びを始めたときに消える（また保存できなければ，また出る）．変わったら通知する．</summary>
    public string? Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    /// <summary>
    /// フォーカスを入れる先を受け取る．受け取ったあとは <see cref="Focus"/> が <see cref="DisplayFocus.None"/> に戻る（頼みは 1 回だけ）．
    /// 別の節を見てから表示の節へ戻ると，同じ裏側に，新しい画面が読み込まれる．
    /// そのたびにフォーカスを入れると，見出しをキーボードで替えているとき，節の中身へフォーカスが奪われてしまうため，最初に読み込まれた画面だけが入れる．
    /// </summary>
    /// <returns>フォーカスを入れる先．頼みがなければ <see cref="DisplayFocus.None"/>．</returns>
    internal DisplayFocus TakeFocus()
    {
        var focus = Focus;
        Focus = DisplayFocus.None;
        return focus;
    }

    /// <summary>
    /// 言語を選ぶ．保存してから，効かせる．
    /// いま効いている言語と同じ，保存している最中，選択肢にない ID は，何もしない（受け付けない）．
    /// 保存できなければ，効かせず，選択を効いている言語へ戻し，<see cref="Message"/> に知らせを入れる．
    /// </summary>
    /// <param name="languageId">選ぶ言語の ID．</param>
    public Task SelectLanguageAsync(string languageId)
    {
        // 選択肢にない ID は受け付けない（選択が，いつも選択肢のどれかであるように）．
        var choice = Languages.FirstOrDefault(language => IsSame(language.Id, languageId));
        if (choice is null)
        {
            return Task.CompletedTask;
        }

        return SelectAsync(
            isInEffect: choice == LanguageInEffect(),
            show: () => Set(ref _selectedLanguage, choice, nameof(SelectedLanguage)),
            save: () => _store.TrySaveLanguage(choice.Id),
            revert: () => Set(ref _selectedLanguage, LanguageInEffect(), nameof(SelectedLanguage)),
            apply: () => _switcher.ApplyLanguage(choice.Id));
    }

    /// <summary>
    /// テーマを選ぶ．保存してから，効かせる．
    /// いま効いているテーマと同じ，保存している最中，選択肢にない ID は，何もしない（受け付けない）．
    /// 保存できなければ，効かせず，効いているテーマを選んだ状態へ戻し，<see cref="Message"/> に知らせを入れる．
    /// </summary>
    /// <param name="themeId">選ぶテーマの ID．</param>
    public Task SelectThemeAsync(string themeId)
    {
        var choice = Themes.FirstOrDefault(theme => IsSame(theme.Id, themeId));
        if (choice is null)
        {
            return Task.CompletedTask;
        }

        return SelectAsync(
            isInEffect: choice.Id == ThemeInEffect(),
            show: () => ShowTheme(choice.Id),
            save: () => _store.TrySaveTheme(choice.Id),
            revert: () => ShowTheme(ThemeInEffect()),
            apply: () => _switcher.ApplyTheme(choice.Id));
    }

    /// <summary>言語もテーマも，同じ流れで選ぶ（<see cref="SelectLanguageAsync"/>，<see cref="SelectThemeAsync"/> の決まり）．</summary>
    /// <param name="isInEffect">選んだものが，いま効いているものと同じか．</param>
    /// <param name="show">選んだものを，選ばれた状態にする（保存している間も，選んだものが見える）．</param>
    /// <param name="save">保存する．保存できたら true．</param>
    /// <param name="revert">選択を，効いているものへ戻す（保存できなかったとき）．</param>
    /// <param name="apply">効かせる（保存できたとき）．</param>
    private async Task SelectAsync(bool isInEffect, Action show, Func<bool> save, Action revert, Action apply)
    {
        // 1. いま効いているものと同じなら，何もしない．2. 保存している最中なら，何もしない（受け付けない）．
        if (isInEffect || IsBusy)
        {
            return;
        }

        bool saved;
        try
        {
            // 最初の await より前に，保存している間であることを立てる（保存が終わる前の，次の選びを受け付けないため）．
            // 次の操作を始めたので，前の操作の結果の知らせ（保存できなかった）は消す（また保存できなければ，また出る）．
            // try の中で行う: 通知先（画面の結び付けなど）が，この通知で例外を投げても，保存している間の印を，真のまま残さない．
            IsBusy = true;
            Message = null;
            show();

            // 保存は，UI のスレッドの外で行う．同期の処理で，ほかの接続が書き込み中だと，約 5 秒戻らないことがあるため．
            // ConfigureAwait(false) は付けない（戻ってから，値を書き換えて，効かせるため）．
            saved = await Task.Run(save);
        }
        finally
        {
            IsBusy = false;
        }

        if (saved)
        {
            // このあと，効かせた先で画面が作り直され，この裏側は捨てられる．
            apply();
        }
        else
        {
            revert();
            Message = _text["viewer.settings.save_failed"];
        }
    }

    /// <summary>テーマの選択肢のうち，指定した ID のものだけを，選ばれた状態にする．</summary>
    private void ShowTheme(string id)
    {
        foreach (var theme in Themes)
        {
            theme.IsSelected = theme.Id == id;
        }
    }

    /// <summary>いま効いている言語の選択肢．知らない ID は，日本語．</summary>
    private LanguageChoice LanguageInEffect() =>
        Languages.FirstOrDefault(language => IsSame(language.Id, _switcher.LanguageId))
        ?? Languages.First(language => language.Id == LanguageIds.Japanese);

    /// <summary>いま効いているテーマの ID．知らない ID は，既定（ダーク）．</summary>
    private string ThemeInEffect() => ThemeLoader.Find(_switcher.ThemeId).Id;

    /// <summary>ID が同じか．設定に保存する ID は，大文字小文字を区別しない（<see cref="Localizer.Load"/>，<see cref="ThemeLoader.Find"/> と同じ）．</summary>
    private static bool IsSame(string id, string other) => string.Equals(id, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 結果を待たずに走らせる．例外は握りつぶさず，呼んだ側の文脈（UI のスレッド）へ流す
    /// （画面全体の，未処理の例外の扱いに任せる）．プロパティの setter から，非同期の処理を呼ぶときに使う．
    /// </summary>
    private static async void Forward(Task task) => await task;
}
