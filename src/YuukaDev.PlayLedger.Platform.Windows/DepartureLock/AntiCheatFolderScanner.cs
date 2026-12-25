using System.Security;
using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

/// <summary>
/// ゲームのフォルダに，アンチチートの印の名前を持つファイルやフォルダがあるかを調べる（名前だけを見る．中身は開かない）．
/// 調べは裏で行い，結果を覚える．どのスレッドから呼んでもよい．
/// </summary>
/// <param name="rescanInterval">覚えた結果が，この時間より古くなったら調べ直す．</param>
/// <param name="scanTimeout">1 回の調べが，この時間を超えたら，やめて「調べられなかった」にする．</param>
/// <param name="time">時間を測る．</param>
/// <param name="log">ログに 1 行書く．</param>
public sealed class AntiCheatFolderScanner(TimeSpan rescanInterval, TimeSpan scanTimeout, TimeProvider time, Action<string> log)
    : IAntiCheatMarkSource
{
    /// <summary>隠し属性のものも見る．読めないフォルダは，黙って空にせず，例外にする．</summary>
    private static readonly EnumerationOptions Entries = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    private readonly Lock _gate = new();

    /// <summary>根のフォルダごとの覚え．<see cref="_gate"/> を取って読み書きする．</summary>
    private readonly Dictionary<string, Memory> _memories = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 根のフォルダを，その場で調べる．直下を 1 階層目として <see cref="AntiCheatMarks.MaxDepth"/> 階層目まで見る．
    /// リンク（再解析点）のフォルダは，名前だけを見て，先へは進まない．
    /// </summary>
    /// <returns>
    /// <see cref="MarkState.Marked"/>（印が見つかった），<see cref="MarkState.Clean"/>（全部を見て，印がなかった），
    /// <see cref="MarkState.Failed"/>（根がない・読めない．または，読めない下位のフォルダがあって，ほかの場所に印がなかった）のどれか．
    /// </returns>
    /// <exception cref="OperationCanceledException">取り消された．</exception>
    public static MarkState Scan(string rootPath, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        try
        {
            return ScanFolder(new DirectoryInfo(rootPath), 1, cancel);
        }
        catch (Exception e) when (IsUnreadable(e) || e is ArgumentException)
        {
            return MarkState.Failed;
        }
    }

    /// <inheritdoc />
    public MarkState Check(string rootPath)
    {
        var root = Path.TrimEndingDirectorySeparator(rootPath);
        lock (_gate)
        {
            if (!_memories.TryGetValue(root, out var memory))
            {
                memory = new Memory();
                _memories.Add(root, memory);
            }

            // 同じ根を，同時に 2 つは調べない．
            if (!memory.Scanning
                && (memory.State == MarkState.Unknown || time.GetElapsedTime(memory.ScannedAt) >= rescanInterval))
            {
                memory.Scanning = true;
                _ = Task.Run(() => ScanAndRemember(root, memory));
            }

            return memory.State;
        }
    }

    /// <summary>
    /// <paramref name="depth"/> は，<paramref name="folder"/> の直下の階層．読めない下位のフォルダ（調べの最中に消えたものを含む）は，
    /// 飛ばして先を見るが，印が見つからなければ <see cref="MarkState.Failed"/> にする（中に印があるかもしれないので，
    /// 「印はない」と言わない）．<paramref name="folder"/> そのものが読めないときは，例外になる．
    /// </summary>
    private static MarkState ScanFolder(DirectoryInfo folder, int depth, CancellationToken cancel)
    {
        var result = MarkState.Clean;
        foreach (var entry in folder.EnumerateFileSystemInfos("*", Entries))
        {
            cancel.ThrowIfCancellationRequested();
            if (AntiCheatMarks.Matches(entry.Name))
            {
                return MarkState.Marked;
            }

            if (depth >= AntiCheatMarks.MaxDepth
                || entry is not DirectoryInfo child
                || child.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            MarkState inside;
            try
            {
                inside = ScanFolder(child, depth + 1, cancel);
            }
            catch (Exception e) when (IsUnreadable(e))
            {
                inside = MarkState.Failed;
            }

            if (inside == MarkState.Marked)
            {
                return MarkState.Marked;
            }

            if (inside == MarkState.Failed)
            {
                result = MarkState.Failed;
            }
        }

        return result;
    }

    private static bool IsUnreadable(Exception e) => e is IOException or UnauthorizedAccessException or SecurityException;

    private void ScanAndRemember(string root, Memory memory)
    {
        var result = MarkState.Failed;
        try
        {
            using var timeout = new CancellationTokenSource(scanTimeout, time);
            result = Scan(root, timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // ログには，根のフォルダの名前だけを書く（フルパスは書かない）．
            log($"アンチチートの印の調べが，時間内に終わりませんでした: {Path.GetFileName(root)}");
        }
        catch (Exception e)
        {
            // 思わぬ例外も握る（裏の調べから外へ出ると，誰にも分からない）．例外の文はフルパスを含みうるので，型の名前だけを書く．
            log($"アンチチートの印の調べに失敗しました: {Path.GetFileName(root)}（{e.GetType().Name}）");
        }
        finally
        {
            // どう終わっても，「調べている最中」のままにしない．
            lock (_gate)
            {
                // 調べ直しに失敗したときは，前の結果を残す．
                if (result != MarkState.Failed || memory.State == MarkState.Unknown)
                {
                    memory.State = result;
                }

                memory.ScannedAt = time.GetTimestamp();
                memory.Scanning = false;
            }
        }
    }

    /// <summary>根のフォルダ 1 つの覚え．</summary>
    private sealed class Memory
    {
        /// <summary>覚えている結果．一度も調べ終わっていなければ Unknown．</summary>
        public MarkState State { get; set; } = MarkState.Unknown;

        /// <summary>最後に調べ終わった時点（<see cref="TimeProvider.GetTimestamp"/>）．</summary>
        public long ScannedAt { get; set; }

        /// <summary>裏で調べている最中か．</summary>
        public bool Scanning { get; set; }
    }
}
