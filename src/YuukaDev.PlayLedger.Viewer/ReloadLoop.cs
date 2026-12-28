namespace YuukaDev.PlayLedger.Viewer;

/// <summary>
/// 読み直しの番を 1 つにまとめる．読んでいる途中に呼ばれたら，新しく読み始めない．
/// 読んでいる間に，見ているもの（<typeparamref name="TKey"/>）が変わっていたら，その結果は出さずに，終わったあと，いまのものをもう一度読む．
/// UI のスレッドから使う．
/// </summary>
/// <param name="current">いま見ているもの．</param>
/// <param name="prepare">呼んだスレッドで呼ぶ．「いま」の時刻などを取って，読む関数を返す．返した関数は，別のスレッドで呼ぶ．</param>
/// <param name="show">読んだ結果を出す．呼んだスレッドで呼ぶ．</param>
internal sealed class ReloadLoop<TKey, TResult>(Func<TKey> current, Func<TKey, Func<TResult>> prepare, Action<TKey, TResult> show)
{
    /// <summary>読んでいる途中か．</summary>
    private bool _isLoading;

    /// <summary>読み直す．</summary>
    public async Task RunAsync()
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        try
        {
            while (true)
            {
                var key = current();
                var load = prepare(key);

                // 読むのは別のスレッドで行い，画面を止めない．ConfigureAwait(false) は付けない（戻ってから値を書き換えるため）．
                var result = await Task.Run(load);

                // 前に見ていたものの内容を，いま見ているものの名前の下に出さない．
                if (EqualityComparer<TKey>.Default.Equals(key, current()))
                {
                    show(key, result);
                    return;
                }
            }
        }
        finally
        {
            _isLoading = false;
        }
    }
}
