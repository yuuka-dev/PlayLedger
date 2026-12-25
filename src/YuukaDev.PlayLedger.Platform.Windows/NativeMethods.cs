using System.Runtime.InteropServices;

namespace YuukaDev.PlayLedger.Platform.Windows;

/// <summary>
/// Windows API の宣言．注入・メモリの読み取り・フックに当たる API は置かない．
/// ゲームのプロセスに対して使うのは，一覧の取得とウィンドウタイトルの読み取り，それに止める・戻す・終了だけ．
/// 止める・戻す・終了は，出発ロックの <c>Win32ProcessController</c> だけが使う．
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>プロセスの exe の場所と開始時刻を読むのに足りる，最小のアクセス権．</summary>
    internal const uint ProcessQueryLimitedInformation = 0x1000;

    /// <summary>プロセスを終了させるアクセス権．</summary>
    internal const uint ProcessTerminate = 0x0001;

    /// <summary>プロセスを一時停止・再開するアクセス権．</summary>
    internal const uint ProcessSuspendResume = 0x0800;

    /// <summary>まだ終わっていないプロセスの終了コード（STILL_ACTIVE）．</summary>
    internal const uint StillActive = 259;

    internal const int ErrorInvalidParameter = 87;

    internal const int ErrorInsufficientBuffer = 122;

    /// <summary>NTSTATUS の STATUS_PROCESS_IS_TERMINATING．</summary>
    internal const int StatusProcessIsTerminating = unchecked((int)0xC000010A);

    /// <summary>QUERY_USER_NOTIFICATION_STATE の QUNS_RUNNING_D3D_FULL_SCREEN（排他の全画面）．</summary>
    internal const int QunsRunningD3dFullScreen = 3;

    /// <summary>WTS_CURRENT_SESSION．</summary>
    internal const uint WtsCurrentSession = 0xFFFFFFFF;

    /// <summary>WTS_INFO_CLASS の WTSSessionInfo．</summary>
    internal const int WtsSessionInfo = 24;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [LibraryImport("kernel32.dll", EntryPoint = "K32EnumProcesses", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumProcesses([Out] uint[] processIds, uint sizeInBytes, out uint bytesReturned);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryFullProcessImageName(nint process, uint flags, [Out] char[] exeName, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetProcessTimes(nint process, out long creationTime, out long exitTime, out long kernelTime, out long userTime);

    /// <summary>プロセスの全スレッドを一時停止する（回数を Windows が数える）．戻り値は NTSTATUS．</summary>
    [LibraryImport("ntdll.dll")]
    internal static partial int NtSuspendProcess(nint process);

    /// <summary>一時停止を 1 回分戻す．戻り値は NTSTATUS．</summary>
    [LibraryImport("ntdll.dll")]
    internal static partial int NtResumeProcess(nint process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TerminateProcess(nint process, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetExitCodeProcess(nint process, out uint exitCode);

    /// <summary>いまの利用者の状態（全画面かどうかなど）を調べる．戻り値は HRESULT．</summary>
    [LibraryImport("shell32.dll")]
    internal static partial int SHQueryUserNotificationState(out int state);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumWindows(EnumWindowsProc callback, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(nint hwnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
    internal static partial int GetWindowTextLength(nint hwnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetWindowText(nint hwnd, [Out] char[] text, int maxCount);

    [LibraryImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool WtsQuerySessionInformation(nint server, uint sessionId, int infoClass, out nint buffer, out uint bytesReturned);

    [LibraryImport("wtsapi32.dll", EntryPoint = "WTSFreeMemory")]
    internal static partial void WtsFreeMemory(nint memory);

    /// <summary>システムの OEM コードページ（コンソール用のプログラムが出力に使う）．</summary>
    [LibraryImport("kernel32.dll", EntryPoint = "GetOEMCP")]
    internal static partial uint GetOemCodePage();

    /// <summary>PC の終了・サインアウトのとき，このプロセスに合図が届く順番を決める（大きいほど先）．</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetProcessShutdownParameters(uint level, uint flags);
}
