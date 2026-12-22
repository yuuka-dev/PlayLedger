using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using YuukaDev.PlayLedger.Platform.Windows;

namespace YuukaDev.PlayLedger.Recorder;

/// <summary>
/// 調査用．エミュレータなどが実際にどんなウィンドウタイトルを出しているかを書き出す．
/// プリセットのパターンを実物に合わせるために使う．
/// </summary>
internal static class WindowDump
{
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// exe のパスに <paramref name="filter"/> を含むプロセスについて，
    /// 「pid，exe のパス，タイトルを読めたか，全タイトル」を 1 行ずつ UTF-8 で書く．
    /// </summary>
    /// <returns>終了コード．0 は成功．</returns>
    public static int Run(string filter, string outFile)
    {
        var titles = new Win32WindowTitleSource();
        var builder = new StringBuilder();
        foreach (var process in new Win32ProcessSource().Snapshot())
        {
            if (!process.ExePath.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var windowTitles = titles.GetTitles(process.Pid);
            builder
                .Append("pid=").Append(process.Pid)
                .Append("\texe=").Append(process.ExePath)
                .Append("\treadable=").Append(windowTitles is not null)
                .Append("\ttitles=").Append(JsonSerializer.Serialize(windowTitles ?? [], JsonOptions))
                .AppendLine();
        }

        File.WriteAllText(outFile, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return 0;
    }
}
