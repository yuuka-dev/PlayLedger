using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 記録の設定（<see cref="IRecorderSettingsStore"/>）を読んで一覧に出し，変更をその場で保存する節の裏側の，共通の土台．
/// 「記録するもの」と「エミュレータ」の節が，同じ流れで動くよう，次の 3 つを受け持つ（節ごとに書き写さない）．
/// <list type="bullet">
/// <item><description>読む: 読むのは UI のスレッドの外．前の番の読み込みか保存が終わっていなければ，その番は飛ばす．
/// 読み込みに番号を付け，いちばん新しく始めた読み込みより古い番号の結果は，出さない．</description></item>
/// <item><description>変える: 処理中の印を立て，UI のスレッドの外で保存し，保存できたら続けて読み直してから，印を戻す．処理中は，次の変更を受け付けない．</description></item>
/// <item><description>知らせ: 操作の結果の知らせ（保存できなかった，など）と，読めなかった知らせを，種類を分けて持つ．</description></item>
/// </list>
/// 何を一覧に出すか（<see cref="Show"/>）と，どんな変更を当てるか（<see cref="ChangeAsync"/> に渡す関数）は，節が決める．
/// 作りは継承（節と土台の結び付きは強く，節は，土台が呼ぶ順番に頼る．結び付きを強くしたので，理由と代わりの案を残す）．
/// 代わりの案は，流れを部品（別のクラス）にして，節が持つ形．採らなかった理由: 画面は，節の裏側そのものの <see cref="IsBusy"/> と <see cref="Message"/> に結び付くので，
/// 部品が状態を変えるたびに，節へ通知を戻す口が，節ごとに要り，流れの重なりが，口の重なりに替わるだけだったため．
/// UI のスレッドから使う．別のスレッドで動くのは，設定の読み込みと保存だけ（画面を止めないため）．
/// 値の書き換えと通知は，読み込みと保存の前も後も，呼んだ側の文脈（UI のスレッド）で行う．
/// 知らせ（<see cref="Message"/>）は，設定の画面の枠が，節の上に出す（<see cref="ISectionMessage"/>）．
/// </summary>
public abstract class RecorderSettingsSectionViewModel : ObservableObject, IRefreshable, ISectionMessage
{
    /// <summary>保存できなかったときの知らせの，文言のキー．</summary>
    private const string SaveFailedKey = "viewer.settings.save_failed";

    /// <summary>読めなかったときの知らせの，文言のキー．</summary>
    private const string ReadFailedKey = "viewer.settings.read_failed";

    private readonly IRecorderSettingsStore _store;

    private string? _message;
    private bool _isBusy;

    /// <summary>1 回でも読めたか．</summary>
    private bool _hasLoaded;

    /// <summary>操作の結果の知らせ（保存できなかった，など）の文言のキー．なければ null．次の変更を始めたとき，下ろす（読み直しでは下ろさない）．</summary>
    private string? _noticeKey;

    /// <summary>読めなかった知らせを出すか．次に読めたとき，下ろす．</summary>
    private bool _readFailed;

    /// <summary>いま動いている読み込みの数（結果を待っているもの）．</summary>
    private int _readsInFlight;

    /// <summary>いちばん新しく始めた読み込みの番号．これより古い番号の読み込みの結果は，出さない．</summary>
    private int _latestRead;

    /// <summary>作る．何も読まず，何も保存しない（読むのは，読み直しの知らせが来てから）．</summary>
    /// <param name="store">記録の設定の入口．</param>
    /// <param name="text">画面に出す文言（注意の文，知らせなど）．</param>
    protected RecorderSettingsSectionViewModel(IRecorderSettingsStore store, Localizer text)
    {
        _store = store;
        Text = text;
    }

    /// <summary>
    /// 節の上に出す知らせ．なければ null．変わったら通知する．
    /// 操作の結果の知らせ（保存できなかったとき，など．読み直しでは消えない．次の変更を始めたとき消える）と，読めなかったとき（次に読めたとき消える）の 2 種類がある．
    /// 両方あるときは，操作の結果の知らせを出す．
    /// </summary>
    public string? Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    /// <summary>保存している間（保存のあとの読み直しも含む）は真．その間，この節の部品は押せず，次の変更は受け付けない．変わったら通知する．</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    /// <summary>画面に出す文言．</summary>
    protected Localizer Text { get; }

    /// <summary>1 回でも読めたか．まだ 1 回も読めていない間は偽（読めていないのに，「ない」と出さないために使う）．</summary>
    protected bool HasLoaded => _hasLoaded;

    /// <summary>設定を読み直す．前の番の読み込みか保存が終わっていなければ，この番は飛ばす．</summary>
    public Task RefreshAsync() => ReadAsync(afterSaving: false);

    /// <summary>一定の間隔の知らせ．<see cref="RefreshAsync"/> と同じ（設定が別の入口から変わったことや，フォルダが見つかるようになったことを，出す）．</summary>
    public Task TickAsync() => ReadAsync(afterSaving: false);

    /// <summary>ウィンドウが前に出たときの知らせ．<see cref="RefreshAsync"/> と同じ．</summary>
    public Task ActivatedAsync() => ReadAsync(afterSaving: false);

    /// <summary>
    /// 読めた設定と注意を，一覧に出す．UI のスレッドで呼ばれる．
    /// 呼ばれる時点で，読めた印（<see cref="HasLoaded"/>）は，最初の 1 回でも，もう立っている．節は，この順番に頼ってよい（エミュレータの節は，「ない」の出し分けに使う）．
    /// 中身が，いま出しているものと同じ一覧は，入れ替えない（行の実体を替えると，フォーカスやスクロールが乱れるため）．
    /// 同じかは，行の実体や一覧の実体（読むたびに別になる）ではなく，中身で比べる．
    /// </summary>
    /// <param name="loaded">読めた設定と注意．</param>
    /// <param name="isFirst">最初の 1 回か．最初の 1 回は，中身が同じに見えても，必ず出す（読めたことを，画面へ知らせるため）．</param>
    protected abstract void Show(RecorderSettingsRead.Loaded loaded, bool isFirst);

    /// <summary>
    /// 変更を当てて保存し，保存できたら，続けて読み直す．保存している間と，そのあとの読み直しの間は，次の変更を受け付けない．
    /// 窓（選ぶ，確認）は，呼ぶ側が，この関数の前に出す．
    /// </summary>
    /// <param name="edit">いまの設定を受け取り，変更を当てた結果を返す関数．保存の中（別のスレッド）で呼ばれる．</param>
    /// <param name="whenSaved">保存できたとき（読み直しの前）に，呼ぶ側が足す処理．</param>
    /// <param name="whenRejected">変更を当てなかったとき（保存していない）に，理由を受け取る処理．</param>
    /// <param name="whenFailed">開けない・書けないなどで，保存できなかったとき（知らせを出したあと）に，呼ぶ側が足す処理．</param>
    protected async Task ChangeAsync(
        Func<RecorderSettings, EditResult> edit,
        Action? whenSaved = null,
        Action<EditRejection>? whenRejected = null,
        Action? whenFailed = null)
    {
        // 保存している間は，次の変更を受け付けない．
        if (IsBusy)
        {
            return;
        }

        try
        {
            // 最初の await より前に，処理中の印を立てる（保存が終わる前の，次の変更を受け付けないため）．
            // 次の変更を始めたので，前の操作の結果の知らせ（保存できなかった，など）は消す（また保存できなければ，また出る）．
            // try の中で行う: 通知先（画面の結び付けなど）が，この通知で例外を投げても，処理中の印を，真のまま残さない．
            IsBusy = true;
            _noticeKey = null;
            UpdateMessage();

            // 保存は，UI のスレッドの外で行う．ConfigureAwait(false) は付けない（戻ってから，値を書き換えて通知するため）．
            var result = await Task.Run(() => _store.TryUpdate(edit));

            switch (result.Outcome)
            {
                case SaveOutcome.Saved:
                    whenSaved?.Invoke();

                    // 保存したものを，一覧に出す．読み直しが終わるまで，処理中の印は戻さない．
                    await ReadAsync(afterSaving: true);
                    break;

                case SaveOutcome.NotSaved:
                    // 変更を当てなかった．一覧は変えない．
                    whenRejected?.Invoke(result.Rejection);
                    break;

                case SaveOutcome.Failed:
                    _noticeKey = SaveFailedKey;
                    UpdateMessage();
                    whenFailed?.Invoke();
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(result), result.Outcome, "知らない保存の結果です．");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// 操作の結果の知らせ（<paramref name="key"/> の文言）を出す．前の操作の結果の知らせは，これに替わる．
    /// 読み直しでは消えない．次の変更を始めたとき（<see cref="ChangeAsync"/>），または <see cref="ClearNotice"/> で消える．
    /// </summary>
    /// <param name="key">知らせの文言のキー．</param>
    protected void Tell(string key)
    {
        _noticeKey = key;
        UpdateMessage();
    }

    /// <summary>操作の結果の知らせを消す（保存を伴わない，次の操作を始めたとき）．読めなかった知らせは，消さない．</summary>
    protected void ClearNotice()
    {
        _noticeKey = null;
        UpdateMessage();
    }

    /// <summary>
    /// 設定を読んで，一覧に出す．読むのは UI のスレッドの外．
    /// 読めなかったら，一覧は前のまま残して，知らせる．
    /// </summary>
    /// <param name="afterSaving">保存のあとの読み直しか．保存のあとの読み直しは，別の読み込みが終わっていなくても，必ず読む．</param>
    private async Task ReadAsync(bool afterSaving)
    {
        // 前の番の読み込みか，保存が終わっていなければ，その番は飛ばす（読み込みを重ねない）．
        if (!afterSaving && (IsBusy || _readsInFlight > 0))
        {
            return;
        }

        // 最初の await より前に，読んでいる印を立てる（続けて呼ばれたとき，飛ばせるように）．
        var turn = ++_latestRead;
        _readsInFlight++;

        RecorderSettingsRead result;
        try
        {
            // 読むのは，UI のスレッドの外で行う．同期の処理で，ほかの接続が書き込み中だと，約 5 秒戻らないことがあるため．
            // ConfigureAwait(false) は付けない（戻ってから，値を書き換えて通知するため）．
            result = await Task.Run(_store.Read);
        }
        finally
        {
            _readsInFlight--;
        }

        // 読んでいる間に，もっと新しい読み込み（保存のあとの読み直し）が始まっていたら，この結果は古いので出さない．
        if (turn != _latestRead)
        {
            return;
        }

        switch (result)
        {
            case RecorderSettingsRead.Loaded loaded:
                ShowLoaded(loaded);
                break;

            case RecorderSettingsRead.Failed:
                _readFailed = true;
                UpdateMessage();
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(result), result, "知らない読み込みの結果です．");
        }
    }

    /// <summary>読めた設定を，節に出させる．読めなかった知らせを消し，知らせを決め直す．</summary>
    private void ShowLoaded(RecorderSettingsRead.Loaded loaded)
    {
        var isFirst = !_hasLoaded;
        _hasLoaded = true;
        _readFailed = false;

        Show(loaded, isFirst);
        UpdateMessage();
    }

    /// <summary>知らせを，いまの 2 つの印から決める．操作の結果の知らせが先．</summary>
    private void UpdateMessage() =>
        Message = _noticeKey is { } key
            ? Text[key]
            : _readFailed ? Text[ReadFailedKey] : null;
}
