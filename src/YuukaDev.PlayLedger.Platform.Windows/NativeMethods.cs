using System.Runtime.InteropServices;

namespace YuukaDev.PlayLedger.Platform.Windows;

/// <summary>
/// Windows API の宣言．ゲームのプロセスに対して使うのは，一覧の取得とウィンドウタイトルの読み取りだけ
/// （注入・メモリの読み取り・フック・サスペンドに当たる API は置かない）．
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>プロセスの exe の場所と開始時刻を読むのに足りる，最小のアクセス権．</summary>
    internal const uint ProcessQueryLimitedInformation = 0x1000;

    internal const int ErrorInsufficientBuffer = 122;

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
}
