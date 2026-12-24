using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// テスト用の，記録の設定の入口．設定をメモリの中に持つ．
/// <see cref="Read"/> は，いまの設定と <see cref="Warnings"/> の写しを返す．読むたびに，中身は同じで，一覧の実体は別のものを返す
/// （本物は，読むたびに新しい一覧を作る．実体が同じかどうかで，読んだ中身が変わったかを見分ける書き方が，代役でだけ通ってしまわないようにする）．
/// <see cref="TryUpdate"/> は，いまの設定に変更を当て，本物（<see cref="DatabaseRecorderSettingsStore"/>）と同じ決まりで結果を返す
/// （当てたら保存して <see cref="SaveOutcome.Saved"/>，当てなければ保存せずに <see cref="SaveOutcome.NotSaved"/> と理由）．
/// 変更を当てる関数が例外を投げたら，何も変えずに，その例外をそのまま外へ出す．
/// 呼ばれた回数と，呼ばれたスレッドの ID を覚える．<see cref="Gate"/> を入れると，呼び出しを途中で待たせられる．
/// 画面の裏側は，読み書きを別のスレッドで動かすので，ほかのスレッドから触っても壊れないようにしてある．
/// </summary>
/// <param name="settings">最初の設定．渡さなければ，既定の設定．</param>
public sealed class FakeRecorderSettingsStore(RecorderSettings? settings = null) : IRecorderSettingsStore
{
    private readonly Lock _sync = new();
    private readonly List<int> _readThreadIds = [];
    private readonly List<int> _updateThreadIds = [];

    private RecorderSettings _settings = settings ?? RecorderSettings.Default;
    private IReadOnlyList<SettingsWarning> _warnings = [];
    private bool _failNextRead;
    private bool _failNextUpdate;
    private int _reads;
    private int _updates;

    /// <summary>
    /// いまの設定．テストから入れ替えると，別の入口（手での取り込みなど）から設定が変わったことの真似になる（次の呼び出しから見える）．
    /// 入れた実体のまま返す（<see cref="Read"/> が返すのは，この写し）．
    /// </summary>
    public RecorderSettings Settings
    {
        get
        {
            lock (_sync)
            {
                return _settings;
            }
        }

        set
        {
            lock (_sync)
            {
                _settings = value;
            }
        }
    }

    /// <summary><see cref="Read"/> が，設定と一緒に返す注意（返すのは，その写し）．テストから切り替えられる．最初は空．</summary>
    public IReadOnlyList<SettingsWarning> Warnings
    {
        get
        {
            lock (_sync)
            {
                return _warnings;
            }
        }

        set
        {
            lock (_sync)
            {
                _warnings = value;
            }
        }
    }

    /// <summary>真にすると，次の <see cref="Read"/> 1 回だけが <see cref="RecorderSettingsRead.Failed"/> になる（そのあとは，読めるようになる）．</summary>
    public bool FailNextRead
    {
        get
        {
            lock (_sync)
            {
                return _failNextRead;
            }
        }

        set
        {
            lock (_sync)
            {
                _failNextRead = value;
            }
        }
    }

    /// <summary>
    /// 真にすると，次の <see cref="TryUpdate"/> 1 回だけが <see cref="SaveOutcome.Failed"/> になる（そのあとは，保存できるようになる）．
    /// 失敗する呼び出しでは，変更を当てる関数を呼ばず，設定も変えない．
    /// </summary>
    public bool FailNextUpdate
    {
        get
        {
            lock (_sync)
            {
                return _failNextUpdate;
            }
        }

        set
        {
            lock (_sync)
            {
                _failNextUpdate = value;
            }
        }
    }

    /// <summary>
    /// 入れると，<see cref="Read"/> と <see cref="TryUpdate"/> は，この門が開くまで待つ．入れなければ，待たない．
    /// 呼ばれた回数とスレッドは，待つ前に覚える（待っている間も，呼ばれたことが見える）．
    /// <see cref="Read"/> は，返す中身（設定と注意）を，待つ前に決める（本物は，開いて読んだ時点の内容を返す．待っている間にテストが設定を替えても，結果は変わらない）．
    /// <see cref="TryUpdate"/> は，待ったあとの，いまの設定に変更を当てる（本物が，書き込みを取れるまで待ってから，いまの設定を読むのと同じ．
    /// 待っている間に，別の入口が保存した変更は，消えない）．
    /// 上限（<see cref="GateLimit"/>）までに開かなければ，<see cref="TimeoutException"/> を投げる．
    /// </summary>
    public ManualResetEventSlim? Gate { get; set; }

    /// <summary>
    /// <see cref="Gate"/> が開くのを待つ上限．既定は 10 秒．上限までに開かなければ，<see cref="TimeoutException"/> を投げる
    /// （門を開け忘れたテストが，黙って進んで，遅いだけのテストにならないように）．
    /// </summary>
    public TimeSpan GateLimit { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary><see cref="Read"/> が呼ばれた回数（<see cref="FailNextRead"/> で失敗にした呼び出しも数える）．</summary>
    public int Reads
    {
        get
        {
            lock (_sync)
            {
                return _reads;
            }
        }
    }

    /// <summary><see cref="TryUpdate"/> が呼ばれた回数（<see cref="FailNextUpdate"/> で失敗にした呼び出し，変更を当てなかった呼び出しも数える）．</summary>
    public int Updates
    {
        get
        {
            lock (_sync)
            {
                return _updates;
            }
        }
    }

    /// <summary><see cref="Read"/> が呼ばれたスレッドの ID．呼ばれた順．</summary>
    public IReadOnlyList<int> ReadThreadIds
    {
        get
        {
            lock (_sync)
            {
                return [.. _readThreadIds];
            }
        }
    }

    /// <summary><see cref="TryUpdate"/> が呼ばれたスレッドの ID．呼ばれた順．</summary>
    public IReadOnlyList<int> UpdateThreadIds
    {
        get
        {
            lock (_sync)
            {
                return [.. _updateThreadIds];
            }
        }
    }

    /// <inheritdoc />
    public RecorderSettingsRead Read()
    {
        // 返す中身は，待つ前に決める．門で止めている間に設定が替わっても，読んだ時点の中身を返す．
        RecorderSettingsRead result;
        lock (_sync)
        {
            _reads++;
            _readThreadIds.Add(Environment.CurrentManagedThreadId);
            result = _failNextRead
                ? new RecorderSettingsRead.Failed()
                : new RecorderSettingsRead.Loaded(Copy(_settings), _warnings.ToList());
            _failNextRead = false;
        }

        WaitAtGate();
        return result;
    }

    /// <inheritdoc />
    public UpdateResult TryUpdate(Func<RecorderSettings, EditResult> edit)
    {
        bool fails;
        lock (_sync)
        {
            _updates++;
            _updateThreadIds.Add(Environment.CurrentManagedThreadId);
            fails = _failNextUpdate;
            _failNextUpdate = false;
        }

        // 本物は，書き込みを取れるまで待ってから，いまの設定を読んで，変更を当てる．門は，その待ちの代わり．
        WaitAtGate();

        if (fails)
        {
            return new UpdateResult(SaveOutcome.Failed, EditRejection.None);
        }

        // 本物と同じに，読むところから保存するところまでを，ほかの呼び出しと重ねない（本物は，書き込みロックを持ったまま変更を当てる）．
        lock (_sync)
        {
            var edited = edit(_settings);
            if (!edited.Applied)
            {
                return new UpdateResult(SaveOutcome.NotSaved, edited.Rejection);
            }

            _settings = edited.Settings;
            return new UpdateResult(SaveOutcome.Saved, EditRejection.None);
        }
    }

    /// <summary>設定の写し．中身は同じで，一覧は別の実体（本物の読み込みが，読むたびに新しい一覧を作るのと同じ）．</summary>
    /// <param name="source">写す設定．</param>
    private static RecorderSettings Copy(RecorderSettings source) => new(
        source.WatchFolders.ToList(),
        source.ExcludedFolders.ToList(),
        source.ExcludedExePatterns.ToList(),
        source.Emulators.ToList(),
        source.CustomEmulatorKinds.ToList());

    /// <summary>門が入っていれば，開くまで待つ．上限までに開かなければ，黙って進まずに，例外で知らせる．</summary>
    private void WaitAtGate()
    {
        var gate = Gate;
        if (gate is not null && !gate.Wait(GateLimit))
        {
            throw new TimeoutException($"門が，上限の {GateLimit.TotalSeconds:0.##} 秒までに開きませんでした．テストで，門を開け忘れていないか確かめてください．");
        }
    }
}
