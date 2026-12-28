using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class LoadFailureTests
{
    private static readonly Localizer Text = Localizer.Load(Languages.Japanese);

    // 読めなかったときは，同じものの内容を出している場合だけ，残す
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void KeepsShown_Failed_OnlyWhenShowingTheSame(bool isShowingSame, bool expected) =>
        Assert.Equal(expected, LoadFailure.KeepsShown(LoadKind.Failed, isShowingSame));

    // 読めた結果は，前の内容を残す扱いにしない
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KeepsShown_Loaded_IsFalse(bool isShowingSame) =>
        Assert.False(LoadFailure.KeepsShown(LoadKind.Loaded, isShowingSame));

    // データベースがなければ，同じものの内容を出していても，残さない
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KeepsShown_NoDatabase_IsFalse(bool isShowingSame) =>
        Assert.False(LoadFailure.KeepsShown(LoadKind.NoDatabase, isShowingSame));

    // 版が違えば，同じものの内容を出していても，残さない
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KeepsShown_VersionMismatch_IsFalse(bool isShowingSame) =>
        Assert.False(LoadFailure.KeepsShown(LoadKind.VersionMismatch, isShowingSame));

    // 前の内容を残すなら，「読めませんでした」
    [Fact]
    public void MessageOf_FailedKeepingShown_SaysReadFailed() =>
        Assert.Equal("読めませんでした．前に読めた内容を出しています．", LoadFailure.MessageOf(LoadKind.Failed, keepsShown: true, Text));

    // 残す内容がないまま読めなければ，「開けません」
    [Fact]
    public void MessageOf_Failed_SaysCannotOpen() =>
        Assert.Equal("データベースを開けません．ログを確かめてください．", LoadFailure.MessageOf(LoadKind.Failed, keepsShown: false, Text));

    // データベースがまだなければ，そう知らせる
    [Fact]
    public void MessageOf_NoDatabase_SaysNoDatabase() =>
        Assert.Equal("まだ記録がありません．記録係を動かすと，ここに出ます．", LoadFailure.MessageOf(LoadKind.NoDatabase, keepsShown: false, Text));

    // 版が違えば，版が合っていないことを知らせる
    [Fact]
    public void MessageOf_VersionMismatch_SaysVersionMismatch() =>
        Assert.Equal(
            "記録係と画面の版が合っていません．両方を同じ版に入れ替えてください．",
            LoadFailure.MessageOf(LoadKind.VersionMismatch, keepsShown: false, Text));

    // 読めた結果には，読めなかったときの知らせがないので，例外
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MessageOf_Loaded_Throws(bool keepsShown) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LoadFailure.MessageOf(LoadKind.Loaded, keepsShown, Text));
}
