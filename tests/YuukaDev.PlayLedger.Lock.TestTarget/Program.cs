// 止める・戻す・終了させるテストが起こす，試験用のプロセス．スレッドを 2 本足して，全部が待ち続けるだけ（引数はない）．
// テストのホストが落ちても残り続けないように，起動から 5 分たったら，自分で終わる．
// ただし，止められたまま（テストが戻す前にホストが落ちた）のものは，時計も止まるので，残る．そのときは，手で終わらせる．
for (var i = 0; i < 2; i++)
{
    new Thread(SleepForever) { IsBackground = true }.Start();
}

// 主のスレッドが終われば，足した（バックグラウンドの）スレッドごと，プロセスが終わる．
Thread.Sleep(TimeSpan.FromMinutes(5));

static void SleepForever()
{
    while (true)
    {
        Thread.Sleep(200);
    }
}
