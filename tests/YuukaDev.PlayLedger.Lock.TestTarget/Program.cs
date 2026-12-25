// 止める・戻す・終了させるテストが起こす，試験用のプロセス．スレッドを 2 本足して，全部が待ち続けるだけ（引数はない）．
for (var i = 0; i < 2; i++)
{
    new Thread(SleepForever) { IsBackground = true }.Start();
}

SleepForever();

static void SleepForever()
{
    while (true)
    {
        Thread.Sleep(200);
    }
}
