using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LockSettingsJsonTests
{
    /// <summary>設定 W に，上書き 2 つ（休みと，その日だけの時刻）と，AI 用の印 1 つを足したもの．</summary>
    private static LockSettings Full() => LockTestSettings.W() with
    {
        Overrides =
        [
            new(new DateOnly(2026, 12, 27), null),
            new(new DateOnly(2026, 12, 28), new TimeOnly(18, 0)),
        ],
        AiGames = [new GameKey(GameKind.Steam, "730")],
    };

    /// <summary>版とタイムゾーンを書いた JSON に，残りの項目を足す．</summary>
    private static string With(string members) =>
        $$"""{ "Version": 1, "TimeZoneId": "Tokyo Standard Time", {{members}} }""";

    // 保存した形を読み直すと同じ設定になり，もう一度書いても同じ文字列になる
    [Fact]
    public void Serialize_ThenParse_RoundTrips()
    {
        var settings = Full();
        var json = LockSettingsJson.Serialize(settings);

        var loaded = Assert.IsType<LockSettingsRead.Loaded>(LockSettingsJson.Parse(json)).Settings;

        Assert.Equal(settings.TimeZoneId, loaded.TimeZoneId);
        Assert.Equal(settings.Weekly, loaded.Weekly);
        Assert.Equal(settings.Overrides, loaded.Overrides);
        Assert.Equal(settings.LockMinutes, loaded.LockMinutes);
        Assert.Equal(settings.CutoffMinutes, loaded.CutoffMinutes);
        Assert.Equal(settings.AiGames, loaded.AiGames);
        Assert.Equal(json, LockSettingsJson.Serialize(loaded));
    }

    // 保存の形: 時刻は HH:mm，日付は yyyy-MM-dd，曜日と種別は名前で書く
    [Fact]
    public void Serialize_WritesTheDocumentedShape()
    {
        Assert.Equal(
            """{"Version":2,"TimeZoneId":"Tokyo Standard Time","Weekly":{"Wednesday":"20:00"},"Overrides":[{"Date":"2026-12-27","Departure":null},{"Date":"2026-12-28","Departure":"18:00"}],"LockMinutes":60,"CutoffMinutes":180,"AiGames":[{"Kind":"Steam","Value":"730"}],"DefaultDeparture":null,"DeclaredGames":[],"DeclaredEmulators":[]}""",
            LockSettingsJson.Serialize(Full()));
    }

    // README が案内する例のファイルが，そのまま読めて，書いたとおりの設定になること
    [Fact]
    public void ExampleSettingsFile_Parses()
    {
        var json = File.ReadAllText(Path.Combine(TestHelpers.RepositoryRoot(), "docs", "examples", "lock-settings.example.json"));

        var loaded = Assert.IsType<LockSettingsRead.Loaded>(LockSettingsJson.Parse(json)).Settings;

        Assert.Empty(LockSettingsJson.Validate(loaded));
        Assert.Equal("Tokyo Standard Time", loaded.TimeZoneId);
        Assert.Equal(new TimeOnly(17, 30), loaded.Weekly[DayOfWeek.Monday]);
        Assert.Equal(new TimeOnly(20, 0), loaded.Weekly[DayOfWeek.Friday]);
        Assert.False(loaded.Weekly.ContainsKey(DayOfWeek.Sunday));
        Assert.Equal(
            [new DateOverride(new DateOnly(2027, 1, 1), null), new DateOverride(new DateOnly(2027, 1, 6), new TimeOnly(19, 0))],
            loaded.Overrides);
        Assert.Equal(LockDefaults.LockMinutes, loaded.LockMinutes);
        Assert.Equal(LockDefaults.CutoffMinutes, loaded.CutoffMinutes);
        Assert.Equal(
            [new GameKey(GameKind.Steam, "1234560"), new GameKey(GameKind.Folder, "SomeGame")],
            loaded.AiGames);
        Assert.Equal(new TimeOnly(17, 30), loaded.DefaultDeparture);
        Assert.Equal(
            [new GameKey(GameKind.Steam, "2345670"), new GameKey(GameKind.Folder, "AnotherGame")],
            loaded.DeclaredGames);
        Assert.Equal([@"E:\Emu\pcsx2-qt.exe"], loaded.DeclaredEmulators);
    }

    // 並べた順が違うだけの同じ設定は，同じ文字列になる（曜日は日曜が先頭，上書きは日付の順）
    [Fact]
    public void Serialize_SameSettingsInDifferentOrder_ProducesSameText()
    {
        var first = Full() with
        {
            Weekly = new Dictionary<DayOfWeek, TimeOnly>
            {
                [DayOfWeek.Wednesday] = new(20, 0),
                [DayOfWeek.Sunday] = new(9, 0),
                [DayOfWeek.Monday] = new(8, 30),
            },
        };
        var second = first with
        {
            Weekly = new Dictionary<DayOfWeek, TimeOnly>
            {
                [DayOfWeek.Monday] = new(8, 30),
                [DayOfWeek.Wednesday] = new(20, 0),
                [DayOfWeek.Sunday] = new(9, 0),
            },
            Overrides = [.. first.Overrides.Reverse()],
        };

        var json = LockSettingsJson.Serialize(first);

        Assert.Equal(json, LockSettingsJson.Serialize(second));
        Assert.Contains("""{"Sunday":"09:00","Monday":"08:30","Wednesday":"20:00"}""", json);
        Assert.True(json.IndexOf("2026-12-27", StringComparison.Ordinal) < json.IndexOf("2026-12-28", StringComparison.Ordinal));
    }

    // 保存されていない（null）ときは，Missing
    [Fact]
    public void Parse_Null_IsMissing()
    {
        Assert.IsType<LockSettingsRead.Missing>(LockSettingsJson.Parse(null));
    }

    // JSON でないものは，読めない
    [Fact]
    public void Parse_NotJson_IsBroken()
    {
        Assert.IsType<LockSettingsRead.Broken>(LockSettingsJson.Parse("{"));
    }

    // 知らない版（新しい版）は，読めない
    [Fact]
    public void Parse_Version3_IsBroken()
    {
        Assert.IsType<LockSettingsRead.Broken>(
            LockSettingsJson.Parse("""{ "Version": 3, "TimeZoneId": "Tokyo Standard Time" }"""));
    }

    // 版 1（いまの形）は読めて，宣言の項目は空
    [Fact]
    public void Parse_Version1_IsLoaded_WithEmptyDeclared()
    {
        var loaded = Assert.IsType<LockSettingsRead.Loaded>(LockSettingsJson.Parse(
            """{"Version":1,"TimeZoneId":"Tokyo Standard Time","Weekly":{"Wednesday":"20:00"},"Overrides":[],"LockMinutes":60,"CutoffMinutes":180,"AiGames":[{"Kind":"Steam","Value":"730"}]}""")).Settings;

        Assert.Null(loaded.DefaultDeparture);
        Assert.Empty(loaded.DeclaredGames);
        Assert.Empty(loaded.DeclaredEmulators);
        Assert.Equal([new GameKey(GameKind.Steam, "730")], loaded.AiGames);
    }

    // 版 1 に，版 2 の項目があれば，知らない項目として読めない（null や空でも）
    [Theory]
    [InlineData("\"DeclaredGames\": []")]
    [InlineData("\"DeclaredGames\": [ { \"Kind\": \"Steam\", \"Value\": \"730\" } ]")]
    [InlineData("\"DeclaredEmulators\": null")]
    [InlineData("\"defaultdeparture\": null")]
    [InlineData("\"DefaultDeparture\": \"17:30\"")]
    public void Parse_Version1_WithDeclaredKeys_IsBroken(string members)
    {
        Assert.IsType<LockSettingsRead.Broken>(LockSettingsJson.Parse(With(members)));
    }

    // 版 2 で保存して読み直すと，既定の出発の時刻と，選んだゲーム・エミュレータが戻る
    [Fact]
    public void RoundTrip_Version2_KeepsDeclared()
    {
        var settings = Full() with
        {
            DefaultDeparture = new TimeOnly(17, 30),
            DeclaredGames = [new GameKey(GameKind.Steam, "1234560"), new GameKey(GameKind.Folder, "Foo")],
            DeclaredEmulators = [@"E:\Emu\pcsx2-qt.exe"],
        };
        var json = LockSettingsJson.Serialize(settings);

        var loaded = Assert.IsType<LockSettingsRead.Loaded>(LockSettingsJson.Parse(json)).Settings;

        Assert.StartsWith("""{"Version":2,""", json, StringComparison.Ordinal);
        Assert.Contains("\"DefaultDeparture\":\"17:30\"", json, StringComparison.Ordinal);
        Assert.Equal(settings.DefaultDeparture, loaded.DefaultDeparture);
        Assert.Equal(settings.DeclaredGames, loaded.DeclaredGames);
        Assert.Equal(settings.DeclaredEmulators, loaded.DeclaredEmulators);
        Assert.Equal(json, LockSettingsJson.Serialize(loaded));
    }

    // 版 2 でも，宣言の項目の値が使えなければ，全体を読めないものとする
    [Theory]
    [InlineData("\"DefaultDeparture\": \"24:00\"")]
    [InlineData("\"DefaultDeparture\": \"7:30\"")]
    [InlineData("\"DeclaredGames\": [ null ]")]
    [InlineData("\"DeclaredGames\": [ { \"Kind\": \"Nope\", \"Value\": \"x\" } ]")]
    [InlineData("\"DeclaredGames\": [ { \"Kind\": \"Steam\" } ]")]
    [InlineData("\"DeclaredEmulators\": [ null ]")]
    [InlineData("\"DeclaredEmulators\": [ \" \" ]")]
    public void Parse_Version2_UnusableDeclaredValue_IsBroken(string members)
    {
        Assert.IsType<LockSettingsRead.Broken>(LockSettingsJson.Parse(
            $$"""{ "Version": 2, "TimeZoneId": "Tokyo Standard Time", {{members}} }"""));
    }

    // 版 2 でも，版とタイムゾーン以外は省ける（宣言の項目は，なしと空）
    [Fact]
    public void Parse_Version2_OnlyVersionAndTimeZone_HasEmptyDeclared()
    {
        var loaded = Assert.IsType<LockSettingsRead.Loaded>(
            LockSettingsJson.Parse("""{ "Version": 2, "TimeZoneId": "Tokyo Standard Time" }""")).Settings;

        Assert.Null(loaded.DefaultDeparture);
        Assert.Empty(loaded.DeclaredGames);
        Assert.Empty(loaded.DeclaredEmulators);
    }

    // 選んだゲームは Steam と監視フォルダだけ（エミュレータは exe で選ぶ）
    [Fact]
    public void Validate_DeclaredEmulatorKindGame_IsRejected()
    {
        var settings = LockTestSettings.W() with { DeclaredGames = [new(GameKind.Emulator, "PS2|Foo")] };

        Assert.Single(LockSettingsJson.Validate(settings));
    }

    // 同じゲームに，AI 用の印と宣言の両方は付けられない（値の大文字小文字は区別しない）
    [Fact]
    public void Validate_SameGameInAiAndDeclared_IsRejected()
    {
        var settings = LockTestSettings.W() with
        {
            AiGames = [new(GameKind.Folder, "Foo")],
            DeclaredGames = [new(GameKind.Folder, "foo")],
        };

        Assert.Single(LockSettingsJson.Validate(settings));
    }

    // 選んだゲームの重なり（値の大文字小文字は区別しない）は，正しくない
    [Fact]
    public void Validate_DuplicateDeclared_IsRejected()
    {
        var games = LockTestSettings.W() with
        {
            DeclaredGames = [new(GameKind.Folder, "Foo"), new(GameKind.Folder, "FOO")],
        };
        var emulators = LockTestSettings.W() with
        {
            DeclaredEmulators = [@"E:\Emu\pcsx2-qt.exe", @"e:\emu\PCSX2-QT.exe"],
        };

        Assert.Single(LockSettingsJson.Validate(games));
        Assert.Single(LockSettingsJson.Validate(emulators));
    }

    // エミュレータは，絶対パスで持つ
    [Theory]
    [InlineData(@"pcsx2-qt.exe")]
    [InlineData(@"Emu\pcsx2-qt.exe")]
    [InlineData(@"\Emu\pcsx2-qt.exe")]
    [InlineData(@"E:pcsx2-qt.exe")]
    [InlineData("")]
    public void Validate_RelativeEmulatorPath_IsRejected(string path)
    {
        var settings = LockTestSettings.W() with { DeclaredEmulators = [path] };

        Assert.Single(LockSettingsJson.Validate(settings));
    }

    // 知らない項目があるものは，読めない（打ち間違いを黙って無視しない）
    [Fact]
    public void Parse_UnknownMember_IsBroken()
    {
        Assert.IsType<LockSettingsRead.Broken>(LockSettingsJson.Parse(With("\"Extra\": 1")));
    }

    // 版とタイムゾーン以外の項目は，省ける（曜日も上書きも印もなく，長さと締め切りは既定値）
    [Fact]
    public void Parse_OnlyVersionAndTimeZone_UsesDefaults()
    {
        var loaded = Assert.IsType<LockSettingsRead.Loaded>(
            LockSettingsJson.Parse("""{ "Version": 1, "TimeZoneId": "Tokyo Standard Time" }""")).Settings;

        Assert.Equal("Tokyo Standard Time", loaded.TimeZoneId);
        Assert.Empty(loaded.Weekly);
        Assert.Empty(loaded.Overrides);
        Assert.Empty(loaded.AiGames);
        Assert.Equal(60, loaded.LockMinutes);
        Assert.Equal(180, loaded.CutoffMinutes);
    }

    // 手で書いた JSON は，記録の設定の取り込みと同じ読み方（コメントと末尾のカンマを許し，大文字小文字を区別しない）
    [Fact]
    public void Parse_HandWritten_AllowsCommentsTrailingCommasAndAnyCase()
    {
        var loaded = Assert.IsType<LockSettingsRead.Loaded>(LockSettingsJson.Parse(
            """
            {
              // 水曜だけ
              "version": 1,
              "timezoneid": "Tokyo Standard Time",
              "weekly": { "wednesday": "20:00", },
              "aigames": [ { "kind": "steam", "value": "730" }, ],
            }
            """)).Settings;

        Assert.Equal(new TimeOnly(20, 0), loaded.Weekly[DayOfWeek.Wednesday]);
        Assert.Equal([new GameKey(GameKind.Steam, "730")], loaded.AiGames);
    }

    // 曜日の時刻に null を書いたら，その曜日は「なし」
    [Fact]
    public void Parse_NullWeeklyTime_MeansNoTimeOnThatDay()
    {
        var loaded = Assert.IsType<LockSettingsRead.Loaded>(LockSettingsJson.Parse(
            With("""
                "Weekly": { "Monday": null, "Wednesday": "20:00" }
                """))).Settings;

        Assert.Equal([DayOfWeek.Wednesday], loaded.Weekly.Keys);
    }

    // 値の形が違うもの，範囲の外のもの，足りないものは，読めない
    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{ "TimeZoneId": "Tokyo Standard Time" }""")]
    [InlineData("""{ "Version": 1 }""")]
    [InlineData("""{ "Version": 1, "TimeZoneId": " " }""")]
    [InlineData("""{ "Version": 1, "TimeZoneId": "No/Such_Zone" }""")]
    public void Parse_UnusableDocument_IsBroken(string json)
    {
        Assert.IsType<LockSettingsRead.Broken>(LockSettingsJson.Parse(json));
    }

    // 版とタイムゾーンは正しくても，中の値が使えなければ，全体を読めないものとする
    [Theory]
    [InlineData("\"LockMinutes\": 14")]
    [InlineData("\"LockMinutes\": \"60\"")]
    [InlineData("\"CutoffMinutes\": 1441")]
    [InlineData("\"Weekly\": { \"Wednesday\": \"8:00\" }")]
    [InlineData("\"Weekly\": { \"Wednesday\": \"24:00\" }")]
    [InlineData("\"Weekly\": { \"Funday\": \"20:00\" }")]
    [InlineData("\"Weekly\": { \"3\": \"20:00\" }")]
    [InlineData("\"Overrides\": [ { \"Date\": \"2026/12/27\", \"Departure\": null } ]")]
    [InlineData("\"Overrides\": [ { \"Departure\": \"18:00\" } ]")]
    [InlineData("\"Overrides\": [ { \"Date\": \"2026-12-27\", \"Departure\": \"18:00:00\" } ]")]
    [InlineData("\"Overrides\": [ null ]")]
    [InlineData("\"AiGames\": [ { \"Kind\": \"Nope\", \"Value\": \"x\" } ]")]
    [InlineData("\"AiGames\": [ { \"Kind\": \"7\", \"Value\": \"x\" } ]")]
    [InlineData("\"AiGames\": [ { \"Kind\": \"Steam\" } ]")]
    [InlineData("\"AiGames\": [ { \"Kind\": \"Steam\", \"Value\": \" \" } ]")]
    [InlineData("\"AiGames\": [ null ]")]
    public void Parse_UnusableValue_IsBroken(string members)
    {
        Assert.IsType<LockSettingsRead.Broken>(LockSettingsJson.Parse(With(members)));
    }

    // 休みは Departure に null と書く．書き忘れを，休み（ロックしない日）にしない
    [Fact]
    public void Parse_OverrideWithoutDeparture_IsBroken()
    {
        Assert.IsType<LockSettingsRead.Broken>(
            LockSettingsJson.Parse(With("""
                "Overrides": [ { "Date": "2026-12-27" } ]
                """)));
    }

    // 同じ項目を 2 回書いたら，読めない（大文字小文字だけが違う曜日も，同じ項目）
    [Theory]
    [InlineData("\"LockMinutes\": 60, \"LockMinutes\": 90")]
    [InlineData("\"Weekly\": { \"Wednesday\": \"20:00\", \"Wednesday\": \"21:00\" }")]
    [InlineData("\"Weekly\": { \"Wednesday\": \"20:00\", \"wednesday\": \"21:00\" }")]
    public void Parse_DuplicateMember_IsBroken(string members)
    {
        Assert.IsType<LockSettingsRead.Broken>(LockSettingsJson.Parse(With(members)));
    }

    // ロックの長さは 15〜180 分
    [Theory]
    [InlineData(14, true)]
    [InlineData(15, false)]
    [InlineData(180, false)]
    [InlineData(181, true)]
    public void Validate_LockMinutes(int minutes, bool hasProblem)
    {
        var problems = LockSettingsJson.Validate(LockTestSettings.W() with { LockMinutes = minutes });

        Assert.Equal(hasProblem, problems.Count > 0);
    }

    // 締め切りは 60〜1440 分
    [Theory]
    [InlineData(59, true)]
    [InlineData(60, false)]
    [InlineData(1440, false)]
    [InlineData(1441, true)]
    public void Validate_CutoffMinutes(int minutes, bool hasProblem)
    {
        var problems = LockSettingsJson.Validate(LockTestSettings.W() with { CutoffMinutes = minutes });

        Assert.Equal(hasProblem, problems.Count > 0);
    }

    // この PC で引けないタイムゾーンは，正しくない
    [Fact]
    public void Validate_UnknownTimeZone_IsProblem()
    {
        Assert.NotEmpty(LockSettingsJson.Validate(LockTestSettings.W() with { TimeZoneId = "No/Such_Zone" }));
    }

    // 同じ日付の上書きが 2 つあるのは，正しくない
    [Fact]
    public void Validate_DuplicateOverrideDate_IsProblem()
    {
        var date = new DateOnly(2026, 12, 27);
        var settings = LockTestSettings.W() with
        {
            Overrides = [new(date, null), new(date, new TimeOnly(18, 0))],
        };

        Assert.NotEmpty(LockSettingsJson.Validate(settings));
    }

    // 値の大文字小文字だけが違う AI 用の印は，同じゲームの重なり
    [Fact]
    public void Validate_DuplicateAiGame_IgnoringCase_IsProblem()
    {
        var settings = LockTestSettings.W() with
        {
            AiGames = [new(GameKind.Folder, "Game"), new(GameKind.Folder, "game")],
        };

        Assert.NotEmpty(LockSettingsJson.Validate(settings));
    }

    // 種別が違えば，同じ値でも別のゲーム
    [Fact]
    public void Validate_SameValueWithOtherKind_IsNotDuplicate()
    {
        var settings = LockTestSettings.W() with
        {
            AiGames = [new(GameKind.Folder, "a"), new(GameKind.Steam, "a")],
        };

        Assert.Empty(LockSettingsJson.Validate(settings));
    }

    // 保存しても読み直せない値（定義していない種別や曜日）は，正しくない
    [Fact]
    public void Validate_UndefinedKindOrDay_IsProblem()
    {
        var kind = LockTestSettings.W() with { AiGames = [new((GameKind)99, "x")] };
        var day = LockTestSettings.W() with
        {
            Weekly = new Dictionary<DayOfWeek, TimeOnly> { [(DayOfWeek)9] = new(20, 0) },
        };

        Assert.NotEmpty(LockSettingsJson.Validate(kind));
        Assert.NotEmpty(LockSettingsJson.Validate(day));
    }
}
