using System.Globalization;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Declare;

/// <summary>
/// 宣言の確認の窓の裏側．打たれた出発の時刻から，終わりの時刻と長さの文を作る（宣言のロックの設計書 6.1）．
/// 時刻は，打つたびに読み直す．読めない間は，宣言できない．UI のスレッドから使う．
/// </summary>
public sealed class DeclareWindowModel : ObservableObject
{
    private const string PreviewKey = "viewer.declare.window.preview";
    private const string PreviewTomorrowKey = "viewer.declare.window.previewTomorrow";

    private readonly DeclareDialogRequest _request;
    private readonly Localizer _text;
    private readonly DisplayFormat _format;

    private string _timeText;
    private DeclarePreview? _preview;
    private string? _previewText;
    private bool _endsTomorrow;
    private bool _canConfirm;
    private TimeOnly? _departure;

    /// <summary>作る．欄に既定の時刻を入れて（なければ空），終わりの文を作る．</summary>
    /// <param name="request">窓に出すもの．</param>
    /// <param name="text">画面に出す文言．</param>
    /// <param name="format">日付と長さの書き方．</param>
    public DeclareWindowModel(DeclareDialogRequest request, Localizer text, DisplayFormat format)
    {
        _request = request;
        _text = text;
        _format = format;
        _timeText = request.DefaultDeparture is { } departure ? Clock(departure.ToTimeSpan()) : string.Empty;
        Update();
    }

    /// <summary>出発の時刻の欄の文字．はじめは，既定の時刻（なければ空）．</summary>
    public string TimeText
    {
        get => _timeText;
        set
        {
            if (Set(ref _timeText, value))
            {
                Update();
            }
        }
    }

    /// <summary>宣言で止めるゲームとエミュレータの名前．</summary>
    public IReadOnlyList<string> GameNames => _request.GameNames;

    /// <summary>「いまから … まで（これから …），次のゲームを始められません．」の文．時刻を読めない間は null．</summary>
    public string? PreviewText
    {
        get => _previewText;
        private set => Set(ref _previewText, value);
    }

    /// <summary>終わりが，今日より後の日か．真なら，窓は終わりの文を目立たせる．</summary>
    public bool EndsTomorrow
    {
        get => _endsTomorrow;
        private set => Set(ref _endsTomorrow, value);
    }

    /// <summary>宣言できるか（時刻を読めたとき）．</summary>
    public bool CanConfirm
    {
        get => _canConfirm;
        private set => Set(ref _canConfirm, value);
    }

    /// <summary>読めた出発の時刻．読めない間は null．</summary>
    public TimeOnly? Departure
    {
        get => _departure;
        private set => Set(ref _departure, value);
    }

    /// <summary>
    /// 「宣言する」を押したとき．いまの「いま」で出し直して，出発の瞬間が，見せていたものと同じなら真．
    /// 窓を開いている間にその時刻が過ぎて，あすに替わったときは，偽を返して，新しい終わりの文を見せる
    /// （宣言は取り消せないので，見せていない日の回を作らない）．
    /// </summary>
    internal bool Confirm()
    {
        var shown = _preview?.DepartureUtc;
        Update();
        return shown is not null && _preview?.DepartureUtc == shown;
    }

    private static string Clock(TimeSpan time) => time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

    private void Update()
    {
        // 型の名前と，このクラスの TimeText が重なるので，名前空間を付けて呼ぶ．
        var departure = Settings.TimeText.TryParseTime(_timeText, out var time) ? time : null;
        _preview = departure is { } parsed ? _request.Preview(parsed) : null;

        Departure = departure;
        CanConfirm = _preview is not null;
        EndsTomorrow = _preview?.EndsTomorrow ?? false;
        PreviewText = _preview is null ? null : Describe(_preview);
    }

    private string Describe(DeclarePreview preview)
    {
        // 終わりは，画面に出すタイムゾーンの時差で渡される（DeclareDialogRequest.Preview）．「いま」も，同じ時差の時計で見る．
        var endDate = DateOnly.FromDateTime(preview.EndUtc.DateTime);
        var today = DateOnly.FromDateTime((preview.EndUtc - preview.Length).DateTime);

        // 長さは，分を切り上げる（設定の節の「残り」とそろえる）．
        var length = TimeSpan.FromMinutes(Math.Ceiling(preview.Length.TotalMinutes));

        // 夜遅くに過ぎた時刻を打つと，終わりがあすより先の日になる．そのときは「あす」と書かない（日付は出る）．
        var key = preview.EndsTomorrow && endDate == today.AddDays(1) ? PreviewTomorrowKey : PreviewKey;
        return string.Format(
            CultureInfo.InvariantCulture,
            _text[key],
            $"{_format.Date(endDate)} {Clock(preview.EndUtc.TimeOfDay)}",
            _format.DurationLong(length));
    }
}
