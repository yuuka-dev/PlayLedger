using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace YuukaDev.PlayLedger.Platform.Windows;

/// <summary>
/// 記録係の自動起動を，Windows のタスクスケジューラに登録する．
/// <para>
/// タスクは 1 分ごとに記録係を起動しようとする．すでに動いていれば何も起きないので，
/// 「ログオン時に起動する」と「落ちたら 1 分以内に戻る」の両方をこれ 1 つで満たす．
/// 管理者権限は使わない．
/// </para>
/// </summary>
/// <param name="taskName">タスクの名前．</param>
/// <param name="description">タスクの説明の文．省いたときは，記録係の文．</param>
public sealed class AutostartRegistrar(string taskName = AutostartRegistrar.TaskName, string? description = null)
{
    /// <summary>タスクの名前．</summary>
    public const string TaskName = "PlayLedger Recorder";

    /// <summary>タスクの説明の文を省いたときの文（記録係のもの）．</summary>
    private const string RecorderDescription = "PlayLedger の記録係を起動する．落ちても 1 分以内に戻す．";

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>schtasks.exe の終了を待つ上限．</summary>
    private static readonly TimeSpan SchtasksTimeout = TimeSpan.FromSeconds(30);

    /// <summary>ビルドの出力先の一番上のフォルダ名．</summary>
    private static readonly string[] BuildOutputRoots = ["bin", "obj"];

    /// <summary>ビルドの構成の名前（出力先のフォルダ名になる）．</summary>
    private static readonly string[] BuildConfigurations = ["Debug", "Release"];

    /// <summary>タスクの定義（XML）を組み立てる．</summary>
    /// <param name="recorderExePath">記録係の exe の場所．</param>
    /// <param name="userSid">タスクを動かすユーザーの SID．</param>
    /// <param name="includeLogonTrigger">ログオン時にも起動するか．偽なら 1 分ごとの起動だけにする．</param>
    /// <param name="description">タスクの説明の文．省いたときは，記録係の文．</param>
    public static string BuildTaskXml(string recorderExePath, string userSid, bool includeLogonTrigger, string? description = null)
    {
        var triggers = new XElement(Ns + "Triggers");
        if (includeLogonTrigger)
        {
            triggers.Add(new XElement(
                Ns + "LogonTrigger",
                new XElement(Ns + "Enabled", "true"),
                new XElement(Ns + "UserId", userSid)));
        }

        // 過去の時刻から始めて 1 分ごとに，期限なしで繰り返す．
        triggers.Add(new XElement(
            Ns + "TimeTrigger",
            new XElement(Ns + "Enabled", "true"),
            new XElement(Ns + "StartBoundary", "2026-01-01T00:00:00"),
            new XElement(
                Ns + "Repetition",
                new XElement(Ns + "Interval", "PT1M"),
                new XElement(Ns + "StopAtDurationEnd", "false"))));

        var task = new XElement(
            Ns + "Task",
            new XAttribute("version", "1.2"),
            new XElement(
                Ns + "RegistrationInfo",
                new XElement(Ns + "Description", description ?? RecorderDescription)),
            triggers,
            new XElement(
                Ns + "Principals",
                new XElement(
                    Ns + "Principal",
                    new XAttribute("id", "Author"),
                    new XElement(Ns + "UserId", userSid),
                    new XElement(Ns + "LogonType", "InteractiveToken"),
                    new XElement(Ns + "RunLevel", "LeastPrivilege"))),
            new XElement(
                Ns + "Settings",
                // すでに動いていれば，新しく起動しない．
                new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                // ノート PC でも記録する．
                new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                new XElement(Ns + "AllowHardTerminate", "true"),
                new XElement(Ns + "StartWhenAvailable", "true"),
                new XElement(Ns + "RunOnlyIfNetworkAvailable", "false"),
                new XElement(
                    Ns + "IdleSettings",
                    new XElement(Ns + "StopOnIdleEnd", "false"),
                    new XElement(Ns + "RestartOnIdle", "false")),
                new XElement(Ns + "AllowStartOnDemand", "true"),
                new XElement(Ns + "Enabled", "true"),
                new XElement(Ns + "Hidden", "false"),
                new XElement(Ns + "RunOnlyIfIdle", "false"),
                new XElement(Ns + "WakeToRun", "false"),
                // 既定の「72 時間で止める」を外す．
                new XElement(Ns + "ExecutionTimeLimit", "PT0S"),
                new XElement(Ns + "Priority", "7")),
            new XElement(
                Ns + "Actions",
                new XAttribute("Context", "Author"),
                new XElement(
                    Ns + "Exec",
                    new XElement(Ns + "Command", recorderExePath),
                    new XElement(Ns + "Arguments", "--scheduled"))));

        return new XDocument(task).ToString();
    }

    /// <summary>
    /// exe がビルドの出力先（<c>bin</c> や <c>obj</c> の下の <c>Debug</c>／<c>Release</c>）にあるか．
    /// そこにある exe を登録すると，clean やビルドのやり直しで消えたときに，記録係が起動しなくなる．
    /// </summary>
    public static bool IsBuildOutputPath(string exePath)
    {
        // 「bin や obj」と，それより後ろの「Debug や Release」がそろっているときだけ，ビルドの出力先とみなす
        // （bin という名前のフォルダに置いただけ，では決めない）．
        var parts = exePath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        var outputRoot = Array.FindIndex(parts, part => BuildOutputRoots.Contains(part, StringComparer.OrdinalIgnoreCase));
        return outputRoot >= 0
            && parts.Skip(outputRoot + 1).Any(part => BuildConfigurations.Contains(part, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>タスクを登録する（すでにあれば上書きする）．</summary>
    /// <exception cref="ArgumentException">exe がない，または記録係の exe ではない（<c>dotnet.exe</c>）．</exception>
    /// <exception cref="InvalidOperationException">登録できなかった．</exception>
    public void Install(string recorderExePath)
    {
        // 起動できないものを登録すると，1 分ごとに失敗し続けるタスクが残る．
        if (!File.Exists(recorderExePath))
        {
            throw new ArgumentException($"記録係の exe が見つかりません: {recorderExePath}", nameof(recorderExePath));
        }

        if (string.Equals(Path.GetFileName(recorderExePath), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("dotnet.exe は登録できません．記録係の exe（YuukaDev.PlayLedger.Recorder.exe）から実行してください．", nameof(recorderExePath));
        }

        var sid = WindowsIdentity.GetCurrent().User?.Value
            ?? throw new InvalidOperationException("いまのユーザーの SID を取得できません．");
        var xmlPath = Path.Combine(Path.GetTempPath(), $"playledger-task-{Guid.NewGuid():N}.xml");
        try
        {
            // schtasks は UTF-16 の XML を受け付ける．
            File.WriteAllText(xmlPath, BuildTaskXml(recorderExePath, sid, includeLogonTrigger: true, description), Encoding.Unicode);
            var (exitCode, output) = RunSchtasks("/Create", "/TN", taskName, "/XML", xmlPath, "/F");
            if (exitCode != 0)
            {
                throw new InvalidOperationException($"タスクスケジューラへの登録に失敗しました（終了コード {exitCode}）: {output}");
            }
        }
        finally
        {
            try
            {
                File.Delete(xmlPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // 一時ファイルを消せなくても，登録の結果は変えない．
            }
        }
    }

    /// <summary>タスクを消す．なければ何もしない．</summary>
    /// <exception cref="InvalidOperationException">消せなかった．</exception>
    public void Uninstall()
    {
        if (!IsInstalled())
        {
            return;
        }

        var (exitCode, output) = RunSchtasks("/Delete", "/TN", taskName, "/F");
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"タスクスケジューラからの削除に失敗しました（終了コード {exitCode}）: {output}");
        }
    }

    /// <summary>タスクが登録されているか．</summary>
    public bool IsInstalled() => RunSchtasks("/Query", "/TN", taskName).ExitCode == 0;

    private static (int ExitCode, string Output) RunSchtasks(params string[] arguments)
    {
        // schtasks の出力は，システムの OEM コードページ（日本語環境では CP932）．
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding((int)NativeMethods.GetOemCodePage());
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("schtasks.exe を起動できません．");
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(SchtasksTimeout))
        {
            // 固まったまま待ち続けない．
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException("schtasks.exe が時間内に終わりませんでした．");
        }

        return (process.ExitCode, (output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult()).Trim());
    }
}
