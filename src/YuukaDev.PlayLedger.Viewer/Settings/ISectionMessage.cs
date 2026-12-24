namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>節の上に出す知らせを持つ，節の裏側．知らせが変わったら，通知する．</summary>
public interface ISectionMessage
{
    /// <summary>節の上に出す知らせ．なければ null．</summary>
    string? Message { get; }
}
