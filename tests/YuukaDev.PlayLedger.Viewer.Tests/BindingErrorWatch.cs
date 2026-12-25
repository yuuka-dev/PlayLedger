using System.Diagnostics;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 画面の結び付けの失敗（名前の打ち間違いなど）を覚える受け口．
/// WPF は，結び付けに失敗しても例外にせず，診断の出力に書くだけなので，ここで拾う．
/// 診断の設定はプロセス全体のもので，ほかのテストクラスも同時に動くので，作ったスレッド（部品を並べる STA のスレッド）で出た知らせだけを覚える
/// （結び付けの失敗は，その結び付けを動かしたスレッドで，同期に出る）．ほかのスレッドの失敗を，このテストの失敗にしない．
/// 診断の設定（受け口を足す，記録の細かさを変える）と，その後片づけは，<see cref="BindingErrorWatch"/> が受け持つ．
/// </summary>
public sealed class BindingErrorListener : TraceListener
{
    private readonly List<string> _messages = [];

    /// <summary>この受け口を作ったスレッド．</summary>
    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;

    /// <summary>これまでに（作ったスレッドで）出た，結び付けの失敗の知らせ．</summary>
    public string[] Messages
    {
        get
        {
            lock (_messages)
            {
                return [.. _messages];
            }
        }
    }

    /// <inheritdoc />
    public override void Write(string? message)
    {
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
        {
            return;
        }

        lock (_messages)
        {
            _messages.Add(message ?? string.Empty);
        }
    }

    /// <inheritdoc />
    public override void WriteLine(string? message) => Write(message);
}

/// <summary>
/// 画面のテストが共有する，結び付けの失敗を拾う仕掛け．作ると拾い始め（<see cref="BindingErrorListener"/> を足し，記録の細かさを「エラー」にする），
/// 閉じる（<c>using</c> を抜ける）と，診断の設定を，作る前の値へ戻す（プロセス全体の設定なので，ほかのテストに残さない）．
/// 拾った知らせは <see cref="Messages"/>．画面を組み立てて並べたあと，<c>Assert.Empty(watch.Messages)</c> で，結び付けの失敗がなかったことを確かめる．
/// </summary>
public sealed class BindingErrorWatch : IDisposable
{
    private readonly BindingErrorListener _listener = new();
    private readonly SourceLevels _originalLevel;

    /// <summary>結び付けの失敗を拾い始める．</summary>
    public BindingErrorWatch()
    {
        PresentationTraceSources.Refresh();
        _originalLevel = PresentationTraceSources.DataBindingSource.Switch.Level;
        PresentationTraceSources.DataBindingSource.Listeners.Add(_listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
    }

    /// <summary>これまでに（作ったスレッドで）出た，結び付けの失敗の知らせ．</summary>
    public string[] Messages => _listener.Messages;

    /// <summary>拾うのをやめて，診断の設定を，作る前の値へ戻す．</summary>
    public void Dispose()
    {
        PresentationTraceSources.DataBindingSource.Listeners.Remove(_listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = _originalLevel;
    }
}
