using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// テスト用の，記録の設定の入口．設定をメモリの中に持つ．
/// <see cref="Read"/> は，いまの設定と <see cref="Warnings"/> を返す．
/// <see cref="TryUpdate"/> は，いまの設定に変更を当て，本物（<see cref="DatabaseRecorderSettingsStore"/>）と同じ決まりで結果を返す
/// （当てたら保存して <see cref="SaveOutcome.Saved"/>，当てなければ保存せずに <see cref="SaveOutcome.NotSaved"/> と理由）．
/// 呼ばれた回数と，呼ばれたスレッドの ID を覚える．<see cref="Gate"/> を入れると，呼び出しを途中で待たせられる．
/// 画面の裏側は，読み書きを別のスレッドで動かすので，ほかのスレッドから触っても壊れないようにしてある．
/// </summary>
/// <param name="settings">最初の設定．渡さなければ，既定の設定．</param>
public sealed class FakeRecorderSettingsStore(RecorderSettings? settings = null) : IRecorderSettingsStore
{
    /// <summary>門を待つ上限．門が開かなくても，テストが止まり続けないようにする．</summary>
    private static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(10);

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
    /// 変えていないときは，<see cref="Read"/> のたびに，同じ実体を返す．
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

    /// <summary><see cref="Read"/> が，設定と一緒に返す注意．テストから切り替えられる．最初は空．</summary>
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
    /// 入れると，<see cref="Read"/> と <see cref="TryUpdate"/> は，この門が開くまで（上限 10 秒）待ってから，結果を決める．
    /// 呼ばれた回数とスレッドは，待つ前に覚える（待っている間も，呼ばれたことが見える）．入れなければ，待たない．
    /// </summary>
    public ManualResetEventSlim? Gate { get; set; }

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
        bool fails;
        lock (_sync)
        {
            _reads++;
            _readThreadIds.Add(Environment.CurrentManagedThreadId);
            fails = _failNextRead;
            _failNextRead = false;
        }

        Gate?.Wait(HoldLimit);

        if (fails)
        {
            return new RecorderSettingsRead.Failed();
        }

        lock (_sync)
        {
            return new RecorderSettingsRead.Loaded(_settings, _warnings);
        }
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

        Gate?.Wait(HoldLimit);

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
}
