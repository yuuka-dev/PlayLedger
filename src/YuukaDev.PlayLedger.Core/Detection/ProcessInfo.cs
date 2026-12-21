namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>動いているプロセス 1 つ．</summary>
/// <param name="Pid">プロセス ID．</param>
/// <param name="ExePath">exe の場所．</param>
/// <param name="StartUtc">プロセスが始まった時刻．</param>
public sealed record ProcessInfo(int Pid, string ExePath, DateTimeOffset StartUtc);
