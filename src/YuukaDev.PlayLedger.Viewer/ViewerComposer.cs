using System.Windows;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Day;
using YuukaDev.PlayLedger.Viewer.Declare;
using YuukaDev.PlayLedger.Viewer.Highlights;
using YuukaDev.PlayLedger.Viewer.Periods;
using YuukaDev.PlayLedger.Viewer.Settings;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>
/// 枠の中の画面を組み立てる．言語かテーマが替わるたびに，文言と色の一覧を入れ替えて，画面を作り直す（設計書 5.7）．
/// ウィンドウは作り直さない．
/// 設定の画面の節は，上から，記録するもの，エミュレータ，起動，出発ロック，表示の 5 つ．
/// 記録係と自動起動への窓口がないとき（<c>--database</c> を付けた起動）は，起動の節を並べない（設計書 5.10）．出発ロックの節も，止める役への窓口がないときは並べない．
/// ナビの下の「今日は出発する」の裏側も，止める役への窓口があるときだけ作り，画面と一緒に作り直す．
/// 画面の裏側どうしは，互いを知らない．画面から画面へ移る頼み（週・月の画面で日の棒を選ぶ → その日の「日」の画面，
/// 年間ハイライトの画面で月の棒を選ぶ → その月の「週・月」の画面）は，ここが受けて，
/// 移る先の画面に伝えてから，ナビの選択を移す（<see cref="OpenDay"/>，<see cref="OpenMonth"/>）．
/// 作り直しで引き継ぐのは，選んでいる画面の位置，設定で見ている節，日の画面で見ている日，週・月の画面の単位と基準の日（今日を追いかけているかも），
/// 年間ハイライトの画面で見ている年か通算（今年を追いかけているかも）．
/// それ以外（書きかけの入力，種類を選ぶ前の行，スクロールの位置）は引き継がない．節の裏側は，全部，新しく作る．
/// 言語かテーマを替えて作り直した表示の節には，作り直すときに表示の節を見ていれば，操作していた種類の部品へフォーカスを戻す頼みを渡す（<see cref="DisplayFocus"/>）．
/// 別の節や画面を見ていれば，渡さない（あとで表示の節を開いたとき，利用者が選んだ場所から，フォーカスを奪わないため）．
/// UI のスレッドから使う．
/// </summary>
public sealed class ViewerComposer : IAppearanceSwitcher
{
    private readonly ResourceDictionary _resources;
    private readonly Action<Localizer> _setCurrentText;
    private readonly IDayReportSource _daySource;
    private readonly IPeriodReportSource _periodSource;
    private readonly IHighlightReportSource _highlightSource;
    private readonly IDisplaySettingsStore _store;
    private readonly IRecorderSettingsStore _recorderStore;
    private readonly ISettingsDialogs _dialogs;
    private readonly IRecorderControl? _recorderControl;
    private readonly ILockStore _lockStore;
    private readonly ILockControl? _lockControl;
    private readonly IDeclareDialog _declareDialog;
    private readonly BroadFolderRoots _roots;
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
    /// <param name="periodSource">週・月の画面の読み元．作り直しても，同じものを使う．</param>
    /// <param name="highlightSource">年間ハイライトの画面の読み元．作り直しても，同じものを使う．</param>
    /// <param name="store">表示の設定の保存先．</param>
    /// <param name="recorderStore">記録の設定の入口（「記録するもの」と「エミュレータ」の節が使う）．作り直しても，同じものを使う．</param>
    /// <param name="dialogs">フォルダや exe を選ぶ窓と，確認の窓．作り直しても，同じものを使う．</param>
    /// <param name="recorderControl">記録係と自動起動への窓口（「起動」の節が使う）．null なら，起動の節を並べない（<c>--database</c> を付けた起動）．</param>
    /// <param name="lockStore">出発ロックの設定と状態の入口（「出発ロック」の節が使う）．作り直しても，同じものを使う．</param>
    /// <param name="lockControl">止める役と自動起動への窓口（「出発ロック」の節が使う）．null なら，出発ロックの節を並べない（<c>--database</c> を付けた起動）．</param>
    /// <param name="declareDialog">宣言の確認の窓．作り直しても，同じものを使う．</param>
    /// <param name="roots">監視フォルダにするには広すぎる，PC ごとの場所（「記録するもの」の節が，足す前の確認に使う）．</param>
    /// <param name="time">いまの時刻の元．</param>
    /// <param name="zone">日の区切りと，時刻の表示に使うタイムゾーン．</param>
    /// <param name="text">最初の文言．</param>
    /// <param name="theme">最初のテーマ．</param>
    public ViewerComposer(
        ResourceDictionary resources, Action<Localizer> setCurrentText, IDayReportSource daySource, IPeriodReportSource periodSource,
        IHighlightReportSource highlightSource, IDisplaySettingsStore store, IRecorderSettingsStore recorderStore, ISettingsDialogs dialogs,
        IRecorderControl? recorderControl, ILockStore lockStore, ILockControl? lockControl, IDeclareDialog declareDialog, BroadFolderRoots roots, TimeProvider time,
        TimeZoneInfo zone, Localizer text, ThemeInfo theme)
    {
        _resources = resources;
        _setCurrentText = setCurrentText;
        _daySource = daySource;
        _periodSource = periodSource;
        _highlightSource = highlightSource;
        _store = store;
        _recorderStore = recorderStore;
        _dialogs = dialogs;
        _recorderControl = recorderControl;
        _lockStore = lockStore;
        _lockControl = lockControl;
        _declareDialog = declareDialog;
        _roots = roots;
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

        _screens = Build(dayState: null, periodState: null, highlightState: null, settingsKey: null, DisplayFocus.None);
        Shell = new ShellViewModel(EntriesOf(_screens), BuildDeclare());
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
    /// 作り直すときに表示の節を見ていれば，作り直した表示の節は，読み込まれたとき，言語を選ぶ部品へフォーカスを入れる（<see cref="DisplayFocus.Language"/>）．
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

        Rebuild(DisplayFocus.Language);
    }

    /// <summary>
    /// テーマを替えて，画面を作り直す．知らない ID はダークにする．
    /// 呼んだスレッドで，同期に作り直す．戻った時点で，枠の中の画面は，新しいものになっている．
    /// 作り直すときに表示の節を見ていれば，作り直した表示の節は，読み込まれたとき，選ばれているテーマのボタンへフォーカスを入れる（<see cref="DisplayFocus.Theme"/>）．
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

        Rebuild(DisplayFocus.Theme);
    }

    /// <summary>
    /// 週・月の画面の「日を開く」頼みの受け口．いま並べている日の画面にその日を見せてから，ナビの選択を日の画面の項目にする．
    /// 頼んだのが作り直す前の週・月の画面でも，受けるのは，いま並べている日の画面．
    /// </summary>
    /// <param name="date">開く日．</param>
    private void OpenDay(DateOnly date)
    {
        var day = _screens.Day;
        day.Show(date);

        // 先に日を見せてから，選ぶ．枠は，選んでいる画面が変わるとすぐ読み直すので，順が逆だと，移る前の日を読んでしまう．
        Shell.Selected = Shell.Screens.Single(screen => ReferenceEquals(screen.ViewModel, day));
    }

    /// <summary>
    /// 年間ハイライトの画面の「月を開く」頼みの受け口．いま並べている週・月の画面にその月を見せてから，ナビの選択を週・月の画面の項目にする．
    /// 頼んだのが作り直す前の年間ハイライトの画面でも，受けるのは，いま並べている週・月の画面．
    /// </summary>
    /// <param name="month">開く月の中の日（年間ハイライトは，その月の 1 日を渡す）．</param>
    private void OpenMonth(DateOnly month)
    {
        var period = _screens.Period;
        period.ShowMonth(month);

        // 先に月を見せてから，選ぶ（OpenDay と同じ順．逆だと，移る前の期間を読み始めてしまう）．
        Shell.Selected = Shell.Screens.Single(screen => ReferenceEquals(screen.ViewModel, period));
    }

    /// <summary>
    /// 画面を新しく作って，枠に入れ替える．選んでいる画面は，位置で引き継ぐ．
    /// 前の画面の裏側は，ここで値を取り出したあと，触らずに捨てる．
    /// 作り直した表示の節に <paramref name="focus"/> を渡すのは，いま設定の画面を選んでいて，そこで表示の節を見ているときだけ．
    /// 違えば（保存している間に，利用者が別の節や画面へ移ったとき），<see cref="DisplayFocus.None"/> を渡す．
    /// </summary>
    /// <param name="focus">表示の節を見ているときに，作り直した表示の節が，読み込まれたときにフォーカスを入れる先．</param>
    private void Rebuild(DisplayFocus focus)
    {
        var selectedIndex = Shell.SelectedIndex;
        var previous = _screens;
        var isViewingDisplay = ReferenceEquals(Shell.Selected.ViewModel, previous.Settings)
            && previous.Settings.Selected.Key == SettingsViewModel.DisplayKey;

        _screens = Build(
            previous.Day.State, previous.Period.State, previous.Highlight.State, previous.Settings.Selected.Key,
            isViewingDisplay ? focus : DisplayFocus.None);

        // 並びの項目は，毎回，新しい画面の裏側で作る（前の項目と等しい項目を入れると，ナビの選び直しが，古い位置を選ぶことがある）．
        Shell.Replace(EntriesOf(_screens), selectedIndex, BuildDeclare());
    }

    /// <summary>画面の裏側を，いま効いている言語で作る．設定の画面の節の裏側は，毎回，全部，新しく作る．</summary>
    /// <param name="dayState">日の画面が引き継ぐ状態．最初の画面は null．</param>
    /// <param name="periodState">週・月の画面が引き継ぐ状態．最初の画面は null（週で，今日を追いかける）．</param>
    /// <param name="highlightState">年間ハイライトの画面が引き継ぐ状態．最初の画面は null（今年で，今年を追いかける）．</param>
    /// <param name="settingsKey">設定の画面で，最初に見せる節のキー．最初の画面は null（最初の節．記録するもの）．</param>
    /// <param name="focus">表示の節が，読み込まれたときにフォーカスを入れる先．最初の画面は <see cref="DisplayFocus.None"/>．</param>
    private ScreenSet Build(
        DayViewState? dayState, PeriodViewState? periodState, HighlightViewState? highlightState, string? settingsKey, DisplayFocus focus)
    {
        var day = new DayViewModel(_daySource, new DisplayFormat(_text), _text, _time, _zone, dayState);
        var period = new PeriodViewModel(_periodSource, new DisplayFormat(_text), _text, _time, _zone, OpenDay, periodState);
        var highlight = new HighlightViewModel(
            _highlightSource, new DisplayFormat(_text), _text, _time, _zone, OpenMonth, highlightState);

        // 上から，記録するもの，エミュレータ，起動，出発ロック，表示．起動と出発ロックの節は，窓口があるときだけ（--database を付けた起動には，窓口がない）．
        List<SettingsSection> sections =
        [
            new(SettingsViewModel.RecordingKey, _text["viewer.settings.section.recording"], new RecordingSectionViewModel(_recorderStore, _dialogs, _text, _roots)),
            new(SettingsViewModel.EmulatorsKey, _text["viewer.settings.section.emulators"], new EmulatorSectionViewModel(_recorderStore, _dialogs, _text)),
        ];
        if (_recorderControl is not null)
        {
            sections.Add(new(SettingsViewModel.StartupKey, _text["viewer.settings.section.startup"], new StartupSectionViewModel(_recorderControl, _text)));
        }

        if (_lockControl is not null)
        {
            sections.Add(new(
                SettingsViewModel.LockKey,
                _text["viewer.settings.section.lock"],
                new LockSectionViewModel(_lockStore, _lockControl, _dialogs, _text, new DisplayFormat(_text), _time)));
        }

        // 表示の節は，作るときに，この役の LanguageId と ThemeId を見て，選ばれた状態を決める．
        sections.Add(new(SettingsViewModel.DisplayKey, _text["viewer.settings.section.display"], new DisplaySectionViewModel(_store, this, _text, focus)));

        return new ScreenSet(day, period, highlight, new SettingsViewModel(sections, settingsKey));
    }

    /// <summary>ナビの下の「今日は出発する」の裏側を，いま効いている言語で作る．止める役への窓口がなければ null（ボタンを出さない）．</summary>
    private DeclareButtonViewModel? BuildDeclare() => _lockControl is null
        ? null
        : new DeclareButtonViewModel(_lockStore, _lockControl, _declareDialog, _text, new DisplayFormat(_text), _time);

    /// <summary>ナビに並べる項目．「日」，「週・月」，「年間ハイライト」，「設定」の順．呼ぶたびに，新しい項目を作る．</summary>
    private IReadOnlyList<ScreenEntry> EntriesOf(ScreenSet screens) =>
    [
        new ScreenEntry(_text["viewer.nav.day"], screens.Day),
        new ScreenEntry(_text["viewer.nav.period"], screens.Period),
        new ScreenEntry(_text["viewer.nav.highlight"], screens.Highlight),
        new ScreenEntry(_text["viewer.nav.settings"], screens.Settings),
    ];

    /// <summary>枠の中に並べる画面の裏側．</summary>
    /// <param name="Day">日の画面．</param>
    /// <param name="Period">週・月の画面．</param>
    /// <param name="Highlight">年間ハイライトの画面．</param>
    /// <param name="Settings">設定の画面．</param>
    private sealed record ScreenSet(DayViewModel Day, PeriodViewModel Period, HighlightViewModel Highlight, SettingsViewModel Settings);
}
