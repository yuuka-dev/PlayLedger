using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>曜日ごとの出発の時刻の 1 行．行の実体は，読み直しでも使い回す（打ちかけの欄と，フォーカスを残すため）．</summary>
public sealed class WeekdayRow : ObservableObject
{
    private string _timeText = string.Empty;

    /// <summary>作る．行を作るのは <see cref="LockSectionViewModel"/>．</summary>
    /// <param name="day">曜日．</param>
    /// <param name="label">曜日の名前．</param>
    /// <param name="commit">欄を確定したときの処理（<see cref="LockSectionViewModel.CommitWeekdayAsync"/>）．</param>
    internal WeekdayRow(DayOfWeek day, string label, Func<WeekdayRow, Task> commit)
    {
        Day = day;
        Label = label;

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す
        // （画面全体の，未処理の例外の扱いに任せる．DisplaySectionViewModel のコマンドと同じ書き方）．
        CommitCommand = new RelayCommand(async () => await commit(this));
    }

    /// <summary>曜日．</summary>
    public DayOfWeek Day { get; }

    /// <summary>曜日の名前（「月」）．</summary>
    public string Label { get; }

    /// <summary>欄の文字（打ちかけを含む）．空は「なし」．変わったら通知する．</summary>
    public string TimeText
    {
        get => _timeText;
        set => Set(ref _timeText, value);
    }

    /// <summary>欄を確定する（打った値を保存する）．</summary>
    public RelayCommand CommitCommand { get; }

    /// <summary>最後に読んだ（保存されている）値の書き方．</summary>
    internal string SavedText { get; private set; } = string.Empty;

    /// <summary>読んだ値を入れる．打ちかけの欄（欄の文字が，保存されている値と違う）は，上書きしない．</summary>
    internal void Load(string saved)
    {
        var editing = TimeText != SavedText;
        SavedText = saved;
        if (!editing)
        {
            TimeText = saved;
        }
    }

    /// <summary>欄を，保存されている値にする（保存できたとき，打った値と保存されている値が同じとき）．</summary>
    internal void Accept(string saved)
    {
        SavedText = saved;
        TimeText = saved;
    }

    /// <summary>打った値を捨てて，保存されている値に戻す．</summary>
    internal void Revert() => TimeText = SavedText;
}

/// <summary>「その日だけ」の一覧の 1 行．</summary>
/// <param name="Date">日付．</param>
/// <param name="DateText">日付の書き方（「2026-12-27（日）」）．</param>
/// <param name="KindText">「休み」か，出発の時刻．</param>
/// <param name="RemoveCommand">この行を消す命令．</param>
public sealed record OverrideRow(DateOnly Date, string DateText, string KindText, RelayCommand RemoveCommand);

/// <summary>AI に遊ばせるゲームの一覧の 1 行．</summary>
/// <param name="Key">ゲームの鍵．</param>
/// <param name="Name">ゲームの名前（games 表にない鍵は，鍵の値）．</param>
/// <param name="RemoveCommand">この行を外す命令．</param>
public sealed record AiGameRow(GameKey Key, string Name, RelayCommand RemoveCommand);

/// <summary>宣言で止めるゲーム・エミュレータの一覧の 1 行．</summary>
/// <param name="Game">ゲームの鍵．エミュレータの行は null．</param>
/// <param name="EmulatorExe">保存されているエミュレータの exe の場所．ゲームの行は null．</param>
/// <param name="Name">名前（games 表にない鍵は鍵の値，登録のないエミュレータは exe の場所）．</param>
/// <param name="RemoveCommand">この行を外す命令．</param>
public sealed record DeclaredGameRow(GameKey? Game, string? EmulatorExe, string Name, RelayCommand RemoveCommand);
