namespace YuukaDev.PlayLedger.Core.Tests;

public sealed class RecorderSettingsEditorTests
{
    private static RecorderSettings Watching(params string[] folders) => RecorderSettings.Default with { WatchFolders = folders };

    private static RecorderSettings Excluding(params string[] folders) => RecorderSettings.Default with { ExcludedFolders = folders };

    private static RecorderSettings WithPatterns(params string[] patterns) => RecorderSettings.Default with { ExcludedExePatterns = patterns };

    private static RecorderSettings Registered(params EmulatorRegistration[] emulators) => RecorderSettings.Default with { Emulators = emulators };

    // 監視フォルダを足す: 末尾に付く．末尾の区切りは取って保存する（ドライブの直下は，そのまま）
    [Theory]
    [InlineData(@"D:\Games", @"D:\Games")]
    [InlineData(@"D:\Games\", @"D:\Games")]
    [InlineData(@"  D:\Games\\  ", @"D:\Games")]
    [InlineData(@"D:\", @"D:\")]
    [InlineData(@"\\server\share\games\", @"\\server\share\games")]
    [InlineData(@"\\server\share\", @"\\server\share")]
    public void AddWatchFolder_AbsolutePath_AppendsItTrimmed(string input, string saved)
    {
        var before = Watching(@"C:\First");

        var result = RecorderSettingsEditor.AddWatchFolder(before, input);

        Assert.True(result.Applied);
        Assert.Equal([@"C:\First", saved], result.Settings.WatchFolders);
        Assert.Equal([@"C:\First"], before.WatchFolders);
    }

    // 同じ場所（大文字小文字，末尾の区切り，区切りの書き方の違いを除いて同じ）は，足さない
    [Theory]
    [InlineData(@"d:\games")]
    [InlineData(@"D:\Games\")]
    [InlineData("D:/Games")]
    public void AddWatchFolder_SamePlace_IsRejected(string input)
    {
        var before = Watching(@"D:\Games");

        var result = RecorderSettingsEditor.AddWatchFolder(before, input);

        Assert.Equal(EditRejection.AlreadyExists, result.Rejection);
        Assert.Same(before, result.Settings);
    }

    // 絶対パスでないもの，空は，足さない
    [Theory]
    [InlineData("Games", EditRejection.NotAbsolutePath)]
    [InlineData(@"\Games", EditRejection.NotAbsolutePath)]
    [InlineData("D:Games", EditRejection.NotAbsolutePath)]
    [InlineData("", EditRejection.Empty)]
    [InlineData("   ", EditRejection.Empty)]
    public void AddWatchFolder_NotAnAbsolutePath_IsRejected(string input, EditRejection expected) =>
        Assert.Equal(expected, RecorderSettingsEditor.AddWatchFolder(RecorderSettings.Default, input).Rejection);

    // 除外する exe のパターン: 前後の空白を取って，末尾に足す
    [Fact]
    public void AddExcludedExePattern_Pattern_AppendsItTrimmed()
    {
        var result = RecorderSettingsEditor.AddExcludedExePattern(RecorderSettings.Default, "  *Launcher*.exe ");

        Assert.True(result.Applied);
        Assert.Equal([.. RecorderSettings.Default.ExcludedExePatterns, "*Launcher*.exe"], result.Settings.ExcludedExePatterns);
    }

    // 足せないパターン: 空，もうある（大文字小文字を区別しない），フォルダの区切りや : を含む
    [Theory]
    [InlineData("", EditRejection.Empty)]
    [InlineData("   ", EditRejection.Empty)]
    [InlineData("UNINS*.EXE", EditRejection.AlreadyExists)]
    [InlineData(@"bin\game.exe", EditRejection.HasSeparator)]
    [InlineData("bin/game.exe", EditRejection.HasSeparator)]
    [InlineData("C:game.exe", EditRejection.HasSeparator)]
    public void AddExcludedExePattern_Unusable_IsRejected(string input, EditRejection expected) =>
        Assert.Equal(expected, RecorderSettingsEditor.AddExcludedExePattern(RecorderSettings.Default, input).Rejection);

    // 除外フォルダにも，監視フォルダと同じ決まりが効く（末尾に付き，末尾の区切りは取る）．監視フォルダの一覧は変わらない
    [Theory]
    [InlineData(@"D:\Games\_skip", @"D:\Games\_skip")]
    [InlineData(@"D:\Games\_skip\", @"D:\Games\_skip")]
    [InlineData(@"  D:\Games\_skip\\  ", @"D:\Games\_skip")]
    [InlineData(@"D:\", @"D:\")]
    [InlineData(@"\\server\share\skip\", @"\\server\share\skip")]
    public void AddExcludedFolder_AbsolutePath_AppendsItTrimmed(string input, string saved)
    {
        var before = RecorderSettings.Default with { WatchFolders = [@"D:\Games"], ExcludedFolders = [@"C:\First"] };

        var result = RecorderSettingsEditor.AddExcludedFolder(before, input);

        Assert.True(result.Applied);
        Assert.Equal([@"C:\First", saved], result.Settings.ExcludedFolders);
        Assert.Equal([@"D:\Games"], result.Settings.WatchFolders);
        Assert.Equal([@"C:\First"], before.ExcludedFolders);
    }

    // 除外フォルダでも，同じ場所（大文字小文字，末尾の区切り，区切りの書き方の違いを除いて同じ）は足さない
    [Theory]
    [InlineData(@"d:\games\_skip")]
    [InlineData(@"D:\Games\_skip\")]
    [InlineData("D:/Games/_skip")]
    public void AddExcludedFolder_SamePlace_IsRejected(string input)
    {
        var before = Excluding(@"D:\Games\_skip");

        var result = RecorderSettingsEditor.AddExcludedFolder(before, input);

        Assert.Equal(EditRejection.AlreadyExists, result.Rejection);
        Assert.Same(before, result.Settings);
    }

    // 除外フォルダでも，絶対パスでないもの，空は足さない
    [Theory]
    [InlineData("_skip", EditRejection.NotAbsolutePath)]
    [InlineData(@"\_skip", EditRejection.NotAbsolutePath)]
    [InlineData("", EditRejection.Empty)]
    [InlineData("   ", EditRejection.Empty)]
    public void AddExcludedFolder_NotAnAbsolutePath_IsRejected(string input, EditRejection expected) =>
        Assert.Equal(expected, RecorderSettingsEditor.AddExcludedFolder(RecorderSettings.Default, input).Rejection);

    // 「同じ一覧に」あるものだけが重なりになる．監視フォルダにある場所は，除外フォルダには足せる
    [Fact]
    public void AddExcludedFolder_PlaceOnlyInTheWatchFolders_IsAppended()
    {
        var before = Watching(@"D:\Games");

        var result = RecorderSettingsEditor.AddExcludedFolder(before, @"d:\games");

        Assert.True(result.Applied);
        Assert.Equal([@"d:\games"], result.Settings.ExcludedFolders);
        Assert.Equal([@"D:\Games"], result.Settings.WatchFolders);
    }

    // 監視フォルダを消す: 書き方の違い（大文字小文字，末尾の区切り，区切りの種類，前後の空白）を除いて同じ行だけが消える．ほかの行と並びは残る
    [Theory]
    [InlineData(@"d:\games\")]
    [InlineData(@"D:\Games")]
    [InlineData("D:/Games")]
    [InlineData(@"  D:\Games  ")]
    public void RemoveWatchFolder_Existing_RemovesOnlyThatOne(string input)
    {
        var before = Watching(@"C:\First", @"D:\Games", @"E:\Third");

        var result = RecorderSettingsEditor.RemoveWatchFolder(before, input);

        Assert.True(result.Applied);
        Assert.Equal([@"C:\First", @"E:\Third"], result.Settings.WatchFolders);
        Assert.Equal([@"C:\First", @"D:\Games", @"E:\Third"], before.WatchFolders);
    }

    // 消すものがなければ，何も変えない（渡した設定そのものを返す）．前方一致するだけの場所や，その下のフォルダは，消さない
    [Theory]
    [InlineData(@"D:\Gam")]
    [InlineData(@"D:\Games\Sub")]
    [InlineData(@"F:\Games")]
    public void RemoveWatchFolder_Missing_IsNoChange(string input)
    {
        var before = Watching(@"C:\First", @"D:\Games");

        var result = RecorderSettingsEditor.RemoveWatchFolder(before, input);

        Assert.Equal(EditRejection.NoChange, result.Rejection);
        Assert.Same(before, result.Settings);
    }

    // 手で書いた設定には，同じ場所が 2 行あることがある．消すときは，その場所の行を全部消す（画面に，同じ場所が残らない）
    [Fact]
    public void RemoveWatchFolder_SamePlaceTwice_RemovesBoth()
    {
        var before = Watching(@"D:\Games", @"C:\First", @"d:\games\");

        var result = RecorderSettingsEditor.RemoveWatchFolder(before, @"D:\Games");

        Assert.True(result.Applied);
        Assert.Equal([@"C:\First"], result.Settings.WatchFolders);
    }

    // 除外フォルダを消す: 監視フォルダと同じ見方で探し，その行だけが消える．監視フォルダの一覧は変わらない
    [Fact]
    public void RemoveExcludedFolder_Existing_RemovesOnlyThatOne()
    {
        var before = RecorderSettings.Default with
        {
            WatchFolders = [@"D:\Games"],
            ExcludedFolders = [@"C:\First", @"D:\Games\_skip", @"E:\Third"],
        };

        var result = RecorderSettingsEditor.RemoveExcludedFolder(before, @"d:\games\_skip\");

        Assert.True(result.Applied);
        Assert.Equal([@"C:\First", @"E:\Third"], result.Settings.ExcludedFolders);
        Assert.Equal([@"D:\Games"], result.Settings.WatchFolders);
        Assert.Equal([@"C:\First", @"D:\Games\_skip", @"E:\Third"], before.ExcludedFolders);
    }

    // 除外フォルダでも，消すものがなければ何も変えない．監視フォルダにある場所を指しても，除外フォルダの一覧には効かない
    [Theory]
    [InlineData(@"D:\Games\_sk")]
    [InlineData(@"D:\Games")]
    public void RemoveExcludedFolder_Missing_IsNoChange(string input)
    {
        var before = RecorderSettings.Default with { WatchFolders = [@"D:\Games"], ExcludedFolders = [@"D:\Games\_skip"] };

        var result = RecorderSettingsEditor.RemoveExcludedFolder(before, input);

        Assert.Equal(EditRejection.NoChange, result.Rejection);
        Assert.Same(before, result.Settings);
    }

    // パターンを消す: 大文字小文字を区別せずに探し（前後の空白は，あってもなくても同じ），その行だけが消える．ほかの行と並びは残る
    [Theory]
    [InlineData("b*.EXE")]
    [InlineData("  b*.exe ")]
    public void RemoveExcludedExePattern_Existing_RemovesItIgnoringCase(string input)
    {
        var before = WithPatterns("a*.exe", "B*.exe", "c*.exe");

        var result = RecorderSettingsEditor.RemoveExcludedExePattern(before, input);

        Assert.True(result.Applied);
        Assert.Equal(["a*.exe", "c*.exe"], result.Settings.ExcludedExePatterns);
        Assert.Equal(["a*.exe", "B*.exe", "c*.exe"], before.ExcludedExePatterns);
    }

    // 消すものがなければ，何も変えない．パターンの中身は，ワイルドカードの意味では探さない（`*.exe` は `a*.exe` を消さない）
    [Theory]
    [InlineData("z*.exe")]
    [InlineData("*.exe")]
    public void RemoveExcludedExePattern_Missing_IsNoChange(string input)
    {
        var before = WithPatterns("a*.exe", "B*.exe");

        var result = RecorderSettingsEditor.RemoveExcludedExePattern(before, input);

        Assert.Equal(EditRejection.NoChange, result.Rejection);
        Assert.Same(before, result.Settings);
    }

    // 「初期値に戻す」: 足した分も，消した分も，並びを変えた分も，初期値の 6 つの並びに置き換わる
    [Fact]
    public void ResetExcludedExePatterns_Customized_ReplacesWithTheSixDefaults()
    {
        var defaults = RecorderSettings.Default.ExcludedExePatterns;
        IReadOnlyList<string>[] customized =
        [
            [.. defaults, "mine*.exe"],
            [.. defaults.Skip(2)],
            [.. defaults.Reverse()],
        ];

        foreach (var patterns in customized)
        {
            var before = RecorderSettings.Default with { ExcludedExePatterns = patterns };

            var result = RecorderSettingsEditor.ResetExcludedExePatterns(before);

            Assert.True(result.Applied);
            Assert.Equal(defaults, result.Settings.ExcludedExePatterns);
            Assert.Equal(6, result.Settings.ExcludedExePatterns.Count);
            Assert.NotSame(before, result.Settings);
        }
    }

    // もう初期値と同じ並びなら，何も変えない（別のリストでも，中身が同じなら）
    [Fact]
    public void ResetExcludedExePatterns_AlreadyDefault_IsNoChange()
    {
        var copy = RecorderSettings.Default with { ExcludedExePatterns = [.. RecorderSettings.Default.ExcludedExePatterns] };

        var result = RecorderSettingsEditor.ResetExcludedExePatterns(copy);

        Assert.Equal(EditRejection.NoChange, result.Rejection);
        Assert.Same(copy, result.Settings);
    }

    // エミュレータを足す: exe の場所の前後の空白を取り，種類とそろえて末尾に足す
    [Fact]
    public void AddEmulator_ExeAndKind_AppendsTheRegistration()
    {
        var before = Registered(new EmulatorRegistration(@"E:\Emu\vbam.exe", "vbam"));

        var result = RecorderSettingsEditor.AddEmulator(before, @"  E:\Emu\pcsx2-qt.exe ", "pcsx2-qt");

        Assert.True(result.Applied);
        Assert.Equal(
            [new EmulatorRegistration(@"E:\Emu\vbam.exe", "vbam"), new EmulatorRegistration(@"E:\Emu\pcsx2-qt.exe", "pcsx2-qt")],
            result.Settings.Emulators);
        Assert.Equal([new EmulatorRegistration(@"E:\Emu\vbam.exe", "vbam")], before.Emulators);
    }

    // 同じ exe（大文字小文字を区別せずに同じ場所）は，種類が違っても，もう 1 回は登録しない
    [Fact]
    public void AddEmulator_SameExe_IsRejected()
    {
        var before = Registered(new EmulatorRegistration(@"E:\Emu\pcsx2-qt.exe", "pcsx2-qt"));

        var result = RecorderSettingsEditor.AddEmulator(before, @"e:\emu\PCSX2-QT.EXE", "vbam");

        Assert.Equal(EditRejection.AlreadyExists, result.Rejection);
        Assert.Same(before, result.Settings);
    }

    // 足せない登録: 場所が空，場所が絶対パスでない，種類が空，用意した種類にも自作の種類にもない
    [Theory]
    [InlineData("", "pcsx2-qt", EditRejection.Empty)]
    [InlineData("   ", "pcsx2-qt", EditRejection.Empty)]
    [InlineData("pcsx2-qt.exe", "pcsx2-qt", EditRejection.NotAbsolutePath)]
    [InlineData(@"E:\Emu\pcsx2-qt.exe", "", EditRejection.Empty)]
    [InlineData(@"E:\Emu\pcsx2-qt.exe", "   ", EditRejection.Empty)]
    [InlineData(@"E:\Emu\pcsx2-qt.exe", "nope", EditRejection.UnknownKind)]
    public void AddEmulator_Unusable_IsRejected(string exePath, string kindId, EditRejection expected)
    {
        var before = RecorderSettings.Default;

        var result = RecorderSettingsEditor.AddEmulator(before, exePath, kindId);

        Assert.Equal(expected, result.Rejection);
        Assert.Same(before, result.Settings);
    }

    // 自作の種類（CustomEmulatorKinds）の ID でも，足せる
    [Fact]
    public void AddEmulator_CustomKind_IsAccepted()
    {
        var before = RecorderSettings.Default with { CustomEmulatorKinds = [new("mine", "Mine", "X", "^(?<title>.+)$")] };

        var result = RecorderSettingsEditor.AddEmulator(before, @"E:\Emu\mine.exe", "mine");

        Assert.True(result.Applied);
        Assert.Equal([new EmulatorRegistration(@"E:\Emu\mine.exe", "mine")], result.Settings.Emulators);
    }

    // 種類を替える: 同じ exe の行の種類だけが替わる．位置も，ほかの行も，そのまま
    [Fact]
    public void ChangeEmulatorKind_Registered_ReplacesTheKindInPlace()
    {
        var before = Registered(new(@"E:\Emu\a.exe", "vbam"), new(@"E:\Emu\b.exe", "dolphin"));

        var result = RecorderSettingsEditor.ChangeEmulatorKind(before, @"e:\emu\A.EXE", "pcsx2-qt");

        Assert.True(result.Applied);
        Assert.Equal(
            [new EmulatorRegistration(@"E:\Emu\a.exe", "pcsx2-qt"), new EmulatorRegistration(@"E:\Emu\b.exe", "dolphin")],
            result.Settings.Emulators);
        Assert.Equal("vbam", before.Emulators[0].KindId);
    }

    // 同じ種類へ替える（ID の大文字小文字の違いは同じ種類），行がない，のどちらも，何も変えない
    [Theory]
    [InlineData(@"E:\Emu\a.exe", "vbam")]
    [InlineData(@"E:\Emu\a.exe", "VBAM")]
    [InlineData(@"E:\Emu\other.exe", "dolphin")]
    public void ChangeEmulatorKind_SameKindOrMissing_IsNoChange(string exePath, string kindId)
    {
        var before = Registered(new EmulatorRegistration(@"E:\Emu\a.exe", "vbam"));

        var result = RecorderSettingsEditor.ChangeEmulatorKind(before, exePath, kindId);

        Assert.Equal(EditRejection.NoChange, result.Rejection);
        Assert.Same(before, result.Settings);
    }

    // 種類が空，または用意した種類にも自作の種類にもないときは，替えない
    [Theory]
    [InlineData("", EditRejection.Empty)]
    [InlineData("   ", EditRejection.Empty)]
    [InlineData("nope", EditRejection.UnknownKind)]
    public void ChangeEmulatorKind_UnknownKind_IsRejected(string kindId, EditRejection expected)
    {
        var before = Registered(new EmulatorRegistration(@"E:\Emu\a.exe", "vbam"));

        var result = RecorderSettingsEditor.ChangeEmulatorKind(before, @"E:\Emu\a.exe", kindId);

        Assert.Equal(expected, result.Rejection);
        Assert.Same(before, result.Settings);
    }

    // 自作の種類へも替えられる
    [Fact]
    public void ChangeEmulatorKind_CustomKind_IsAccepted()
    {
        var before = RecorderSettings.Default with
        {
            Emulators = [new(@"E:\Emu\a.exe", "vbam")],
            CustomEmulatorKinds = [new("mine", "Mine", "X", "^(?<title>.+)$")],
        };

        var result = RecorderSettingsEditor.ChangeEmulatorKind(before, @"E:\Emu\a.exe", "mine");

        Assert.True(result.Applied);
        Assert.Equal([new EmulatorRegistration(@"E:\Emu\a.exe", "mine")], result.Settings.Emulators);
    }

    // エミュレータを消す: 同じ exe（大文字小文字を区別せずに同じ場所）の行だけが消える．ほかの行と並びは残る
    [Fact]
    public void RemoveEmulator_Registered_RemovesIt()
    {
        var before = Registered(new(@"E:\Emu\a.exe", "vbam"), new(@"E:\Emu\b.exe", "dolphin"), new(@"E:\Emu\c.exe", "ppsspp"));

        var result = RecorderSettingsEditor.RemoveEmulator(before, @"e:\emu\B.EXE");

        Assert.True(result.Applied);
        Assert.Equal(
            [new EmulatorRegistration(@"E:\Emu\a.exe", "vbam"), new EmulatorRegistration(@"E:\Emu\c.exe", "ppsspp")],
            result.Settings.Emulators);
        Assert.Equal(3, before.Emulators.Count);
    }

    // 登録がなければ，何も変えない（渡した設定そのものを返す）
    [Fact]
    public void RemoveEmulator_Missing_IsNoChange()
    {
        var before = Registered(new EmulatorRegistration(@"E:\Emu\a.exe", "vbam"));

        var result = RecorderSettingsEditor.RemoveEmulator(before, @"E:\Emu\other.exe");

        Assert.Equal(EditRejection.NoChange, result.Rejection);
        Assert.Same(before, result.Settings);
    }

    // 空や空白だけを渡しても，何も消さず，何も替えない（探す相手がない）
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void RemoveEdits_BlankInput_AreNoChange(string blank)
    {
        var before = RecorderSettings.Default with
        {
            WatchFolders = [@"D:\Games"],
            ExcludedFolders = [@"D:\Games\_skip"],
            Emulators = [new(@"E:\Emu\a.exe", "vbam")],
        };

        EditResult[] results =
        [
            RecorderSettingsEditor.RemoveWatchFolder(before, blank),
            RecorderSettingsEditor.RemoveExcludedFolder(before, blank),
            RecorderSettingsEditor.RemoveExcludedExePattern(before, blank),
            RecorderSettingsEditor.ChangeEmulatorKind(before, blank, "dolphin"),
            RecorderSettingsEditor.RemoveEmulator(before, blank),
        ];

        Assert.All(results, result =>
        {
            Assert.Equal(EditRejection.NoChange, result.Rejection);
            Assert.Same(before, result.Settings);
        });
    }

    // 自作の種類は，画面に出していない設定．どの変更を当てても，渡したものと同じ参照のまま残る（消さない）
    [Fact]
    public void EveryEdit_KeepsTheCustomEmulatorKinds()
    {
        foreach (var edit in AppliedEdits())
        {
            var before = Everything();

            var result = edit.Apply(before);

            Assert.True(result.Applied, edit.Name);
            Assert.Same(before.CustomEmulatorKinds, result.Settings.CustomEmulatorKinds);
        }
    }

    // 渡した設定は，どの変更でも書き換えない（リストに直接足したり消したりせず，新しい設定を返す）
    [Fact]
    public void EveryEdit_DoesNotChangeTheGivenSettings()
    {
        foreach (var edit in AppliedEdits())
        {
            var before = Everything();
            var watch = before.WatchFolders.ToArray();
            var excluded = before.ExcludedFolders.ToArray();
            var patterns = before.ExcludedExePatterns.ToArray();
            var emulators = before.Emulators.ToArray();
            var kinds = before.CustomEmulatorKinds.ToArray();

            var result = edit.Apply(before);

            Assert.True(result.Applied, edit.Name);
            Assert.NotSame(before, result.Settings);
            Assert.Equal(watch, before.WatchFolders);
            Assert.Equal(excluded, before.ExcludedFolders);
            Assert.Equal(patterns, before.ExcludedExePatterns);
            Assert.Equal(emulators, before.Emulators);
            Assert.Equal(kinds, before.CustomEmulatorKinds);
        }
    }

    private sealed record NamedEdit(string Name, Func<RecorderSettings, EditResult> Apply);

    /// <summary>10 個の変更を，どれも「当たる」形で 1 回ずつ並べる（渡す設定は <see cref="Everything"/>）．</summary>
    private static NamedEdit[] AppliedEdits() =>
    [
        new(nameof(RecorderSettingsEditor.AddWatchFolder), s => RecorderSettingsEditor.AddWatchFolder(s, @"F:\More")),
        new(nameof(RecorderSettingsEditor.RemoveWatchFolder), s => RecorderSettingsEditor.RemoveWatchFolder(s, @"D:\Games")),
        new(nameof(RecorderSettingsEditor.AddExcludedFolder), s => RecorderSettingsEditor.AddExcludedFolder(s, @"F:\More")),
        new(nameof(RecorderSettingsEditor.RemoveExcludedFolder), s => RecorderSettingsEditor.RemoveExcludedFolder(s, @"D:\Games\_skip")),
        new(nameof(RecorderSettingsEditor.AddExcludedExePattern), s => RecorderSettingsEditor.AddExcludedExePattern(s, "more*.exe")),
        new(nameof(RecorderSettingsEditor.RemoveExcludedExePattern), s => RecorderSettingsEditor.RemoveExcludedExePattern(s, "mine*.exe")),
        new(nameof(RecorderSettingsEditor.ResetExcludedExePatterns), RecorderSettingsEditor.ResetExcludedExePatterns),
        new(nameof(RecorderSettingsEditor.AddEmulator), s => RecorderSettingsEditor.AddEmulator(s, @"E:\Emu\b.exe", "mine")),
        new(nameof(RecorderSettingsEditor.ChangeEmulatorKind), s => RecorderSettingsEditor.ChangeEmulatorKind(s, @"E:\Emu\a.exe", "mine")),
        new(nameof(RecorderSettingsEditor.RemoveEmulator), s => RecorderSettingsEditor.RemoveEmulator(s, @"E:\Emu\a.exe")),
    ];

    /// <summary>自作の種類を 1 つ持ち，どの変更も当たる設定．リストは，中身を直接変えられる <see cref="List{T}"/> にしてある．</summary>
    private static RecorderSettings Everything() => RecorderSettings.Default with
    {
        WatchFolders = new List<string> { @"D:\Games" },
        ExcludedFolders = new List<string> { @"D:\Games\_skip" },
        ExcludedExePatterns = new List<string>([.. RecorderSettings.Default.ExcludedExePatterns, "mine*.exe"]),
        Emulators = new List<EmulatorRegistration> { new(@"E:\Emu\a.exe", "vbam") },
        CustomEmulatorKinds = new List<EmulatorKind> { new("mine", "Mine", "X", "^(?<title>.+)$") },
    };
}
