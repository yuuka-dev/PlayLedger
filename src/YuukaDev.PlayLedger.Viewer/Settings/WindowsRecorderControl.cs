using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Platform.Windows;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 本物の，記録係と自動起動への窓口（<see cref="IRecorderControl"/>）．
/// 自動起動は，Windows 専用の部品（<see cref="AutostartRegistrar"/>）を直接使う（結び付きは強い）．
/// 理由: 登録，解除，「登録されているか」が，もう部品にあり，画面のプロジェクトの参照が 1 つ増えるだけで済む（画面は，もともと Windows 専用）．
/// 代わりの案: 記録係のコマンド（<c>--install-autostart</c>）を，画面から起こす．採らなかった理由: 「登録されているか」を答えるコマンドを足すことになり，
/// 結果は終了コードでしか受け取れないため．画面の裏側は，窓口（<see cref="IRecorderControl"/>）だけを見るので，結び付きは，このクラスに収まる．
/// 記録係が動いているかは，記録係が多重起動を防ぐために持つ印（名前つきの Mutex）があるかで見る．
/// どの呼び出しも，Windows のプログラムを起こしたり，ファイルを見たりするので，UI のスレッドから呼ばない．
/// </summary>
/// <param name="recorderExePath">記録係の exe の場所（画面と同じフォルダ）．</param>
/// <param name="registrar">自動起動の登録・解除・確認の部品．</param>
/// <param name="log">ログに 1 行書く関数．</param>
/// <param name="mutexName">記録係が持つ，多重起動の印の名前．テストが，本物の印に触れないよう，別の名前を渡す．</param>
public sealed class WindowsRecorderControl(
    string recorderExePath, AutostartRegistrar registrar, Action<string> log,
    string mutexName = RecorderInstance.MutexName) : IRecorderControl
{
    /// <summary>自動起動の登録・解除ができなかったときの，ログの 1 行の頭．あとに，例外の型と内容が続く．</summary>
    private const string AutostartLogHead = "error autostart:";

    /// <summary>記録係を起こせなかったときの，ログの 1 行の頭．</summary>
    private const string StartLogHead = "error start recorder:";

    /// <inheritdoc />
    public bool RecorderExeExists() => File.Exists(recorderExePath);

    /// <inheritdoc />
    public bool IsBuildOutput() => AutostartRegistrar.IsBuildOutputPath(recorderExePath);

    /// <summary>
    /// 自動起動が登録されているか．Windows のプログラム（schtasks.exe）を起こせない（<see cref="Win32Exception"/>，<see cref="InvalidOperationException"/>），
    /// 時間内に終わらない（<see cref="InvalidOperationException"/>）ときは，調べられなかったものとして，理由をログに残して null．
    /// それ以外の例外は，プログラムの誤りなので，外へ出す．
    /// </summary>
    public bool? IsAutostartInstalled()
    {
        try
        {
            return registrar.IsInstalled();
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            log($"{AutostartLogHead} {ReadFailure.Describe(e)}");
            return null;
        }
    }

    /// <summary>
    /// 自動起動を登録する．exe がない・記録係の exe でない（<see cref="ArgumentException"/>），登録できなかった・時間内に終わらない（<see cref="InvalidOperationException"/>），
    /// Windows のプログラム（schtasks.exe）を起こせない（<see cref="Win32Exception"/>），schtasks に渡す一時ファイルを書けない
    /// （<see cref="IOException"/>，<see cref="UnauthorizedAccessException"/>．一時フォルダがない，ディスクがいっぱい，など）ときは，理由をログに残して false．
    /// それ以外の例外は，プログラムの誤りなので，外へ出す．
    /// </summary>
    public bool TryInstallAutostart()
    {
        try
        {
            registrar.Install(recorderExePath);
            return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception or IOException or UnauthorizedAccessException)
        {
            log($"{AutostartLogHead} {ReadFailure.Describe(e)}");
            return false;
        }
    }

    /// <summary>
    /// 自動起動を解除する．解除できなかった・時間内に終わらない（<see cref="InvalidOperationException"/>），
    /// Windows のプログラム（schtasks.exe）を起こせない（<see cref="Win32Exception"/>．解除の前に，登録されているかを調べるときにも出る）ときは，
    /// 理由をログに残して false．それ以外の例外は，プログラムの誤りなので，外へ出す．
    /// </summary>
    public bool TryUninstallAutostart()
    {
        try
        {
            registrar.Uninstall();
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            log($"{AutostartLogHead} {ReadFailure.Describe(e)}");
            return false;
        }
    }

    /// <summary>
    /// 記録係が動いているか．多重起動の印（名前つきの Mutex）が開ければ，動いている（開けたら，すぐ離す）．
    /// 印はあるが，開く権限がない（<see cref="UnauthorizedAccessException"/>．別の権限で動いている）ときも，動いているものとして扱う．
    /// </summary>
    public bool IsRecorderRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting(mutexName, out var mutex))
            {
                return false;
            }

            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// 記録係を，引数なしで起こす（作業フォルダは，exe のフォルダ）．起こしたプロセスの終了は待たない．
    /// exe がなければ，起こさずに，ログに残して false．起こせなかったとき（<see cref="Win32Exception"/>，<see cref="InvalidOperationException"/>，
    /// <see cref="IOException"/>）も，ログに残して false．それ以外の例外は，プログラムの誤りなので，外へ出す．
    /// </summary>
    public bool TryStartRecorder()
    {
        if (!File.Exists(recorderExePath))
        {
            log($"{StartLogHead} the recorder exe was not found: {recorderExePath}");
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo(recorderExePath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(recorderExePath) ?? string.Empty,
            };

            // 終了は待たない．閉じるのは，こちらの Process の入れ物だけで，起こした記録係は止まらない．
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("記録係を起動できません．");
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            log($"{StartLogHead} {ReadFailure.Describe(e)}");
            return false;
        }
    }
}
