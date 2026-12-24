using System.Windows;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Day;
using YuukaDev.PlayLedger.Viewer.Settings;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>
/// 枠の中の画面を組み立てる．言語かテーマが替わるたびに，文言と色の一覧を入れ替えて，画面を作り直す（設計書 5.7）．
/// ウィンドウは作り直さない．
/// 作り直しで引き継ぐのは，選んでいる画面の位置，設定で見ている節，日の画面で見ている日．
/// それ以外（書きかけの入力，スクロールの位置）は引き継がない．
/// UI のスレッドから使う．
/// </summary>
public sealed class ViewerComposer : IAppearanceSwitcher
{
    private readonly ResourceDictionary _resources;
    private readonly Action<Localizer> _setCurrentText;
    private readonly IDayReportSource _daySource;
    private readonly IDisplaySettingsStore _store;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;

    /// <summary>いま効いている言語の文言．</summary>
    private Localizer _text;

    /// <summary>いま <see cref="_resources"/> に入れている色の一覧．テーマを替えるときは，新しい一覧を足したあとで，これを外す．</summary>
    private ResourceDictionary _colors;

    /// <summary>いま枠に並べている画面の裏側．作り直すときに，ここから引き継ぐ値を取り出す．</summary>
    private ScreenSet _screens;

    /// <summary>
    /// 作る．色の一覧を <paramref name="resources"/> に足し，XAML が引く文言を入れてから，最初の画面を作って並べる．
    /// </summary>
    /// <param name="resources">色の一覧を入れる先（製品では，アプリ全体の <c>Application.Resources</c>）．</param>
    /// <param name="setCurrentText">XAML が引く文言（<c>Texts.Current</c>）を入れ替える関数．</param>
    /// <param name="daySource">日の画面の読み元．作り直しても，同じものを使う．</param>
    /// <param name="store">表示の設定の保存先．</param>
    /// <param name="time">いまの時刻の元．</param>
    /// <param name="zone">日の区切りと，時刻の表示に使うタイムゾーン．</param>
    /// <param name="text">最初の文言．</param>
    /// <param name="theme">最初のテーマ．</param>
    public ViewerComposer(
        ResourceDictionary resources, Action<Localizer> setCurrentText, IDayReportSource daySource, IDisplaySettingsStore store,
        TimeProvider time, TimeZoneInfo zone, Localizer text, ThemeInfo theme)
    {
        _resources = resources;
        _setCurrentText = setCurrentText;
        _daySource = daySource;
        _store = store;
        _time = time;
        _zone = zone;

        // 先に，この役の状態を決める．画面（表示の節）は，作るときに，ここを見て，選ばれた状態を決める．
        _text = text;
        LanguageId = text.LanguageId;
        ThemeId = theme.Id;

        // 画面は，色を名前で引き，文言を読み込むときに引くので，どちらも，画面を作る前に入れる．
        _colors = ThemeLoader.Load(theme.ResourceName);
        _resources.MergedDictionaries.Add(_colors);
        _setCurrentText(text);

        _screens = Build(dayState: null, settingsKey: null);
        Shell = new ShellViewModel(EntriesOf(_screens));
    }

    /// <summary>枠の裏側．ウィンドウに渡す．作り直しても，同じもの（中の並びだけが入れ替わる）．</summary>
    public ShellViewModel Shell { get; }

    /// <inheritdoc />
    public string LanguageId { get; private set; }

    /// <inheritdoc />
    public string ThemeId { get; private set; }

    /// <summary>
    /// 言語を替えて，画面を作り直す．知らない ID は日本語にする．
    /// 呼んだスレッドで，同期に作り直す．戻った時点で，枠の中の画面は，新しいものになっている．
    /// 呼んだ側（古い画面の裏側）には，作り直したあと，触らない．
    /// </summary>
    /// <param name="languageId">効かせる言語の ID．</param>
    public void ApplyLanguage(string languageId)
    {
        var text = Localizer.Load(languageId);

        // XAML が引く文言を入れ替えてから，作り直す（作り直した画面が，新しい言語で引き直す）．
        _setCurrentText(text);

        // 作り直す前に，この役の状態を新しくする．作り直した表示の節が，ここを見て，選ばれた状態を決める．
        _text = text;
        LanguageId = text.LanguageId;

        Rebuild();
    }

    /// <summary>
    /// テーマを替えて，画面を作り直す．知らない ID はダークにする．
    /// 呼んだスレッドで，同期に作り直す．戻った時点で，枠の中の画面は，新しいものになっている．
    /// 呼んだ側（古い画面の裏側）には，作り直したあと，触らない．
    /// </summary>
    /// <param name="themeId">効かせるテーマの ID．</param>
    public void ApplyTheme(string themeId)
    {
        var theme = ThemeLoader.Find(themeId);
        var colors = ThemeLoader.Load(theme.ResourceName);

        // 新しい一覧を先に足して，前の一覧をあとで外す（色のない瞬間を作らない．あとから足した一覧が先に引かれる）．
        _resources.MergedDictionaries.Add(colors);
        _resources.MergedDictionaries.Remove(_colors);
        _colors = colors;

        // 作り直す前に，この役の状態を新しくする．作り直した表示の節が，ここを見て，選ばれた状態を決める．
        ThemeId = theme.Id;

        Rebuild();
    }

    /// <summary>
    /// 画面を新しく作って，枠に入れ替える．選んでいる画面は，位置で引き継ぐ．
    /// 前の画面の裏側は，ここで値を取り出したあと，触らずに捨てる．
    /// </summary>
    private void Rebuild()
    {
        var selectedIndex = Shell.SelectedIndex;
        var previous = _screens;

        _screens = Build(previous.Day.State, previous.Settings.Selected.Key);

        // 並びの項目は，毎回，新しい画面の裏側で作る（前の項目と等しい項目を入れると，ナビの選び直しが，古い位置を選ぶことがある）．
        Shell.Replace(EntriesOf(_screens), selectedIndex);
    }

    /// <summary>画面の裏側を，いま効いている言語で作る．</summary>
    /// <param name="dayState">日の画面が引き継ぐ状態．最初の画面は null．</param>
    /// <param name="settingsKey">設定の画面で，最初に見せる節のキー．最初の画面は null（最初の節）．</param>
    private ScreenSet Build(DayViewState? dayState, string? settingsKey)
    {
        var day = new DayViewModel(_daySource, new DisplayFormat(_text), _text, _time, _zone, dayState);

        // 表示の節は，作るときに，この役の LanguageId と ThemeId を見て，選ばれた状態を決める．
        var display = new DisplaySectionViewModel(_store, this, _text);
        var settings = new SettingsViewModel(
            [new SettingsSection(SettingsViewModel.DisplayKey, _text["viewer.settings.section.display"], display)], settingsKey);

        return new ScreenSet(day, settings);
    }

    /// <summary>ナビに並べる項目．「日」，「設定」の順．呼ぶたびに，新しい項目を作る．</summary>
    private IReadOnlyList<ScreenEntry> EntriesOf(ScreenSet screens) =>
    [
        new ScreenEntry(_text["viewer.nav.day"], screens.Day),
        new ScreenEntry(_text["viewer.nav.settings"], screens.Settings),
    ];

    /// <summary>枠の中に並べる画面の裏側．</summary>
    /// <param name="Day">日の画面．</param>
    /// <param name="Settings">設定の画面．</param>
    private sealed record ScreenSet(DayViewModel Day, SettingsViewModel Settings);
}
