using System.Security;
using Microsoft.Win32;

namespace YuukaDev.PlayLedger.Platform.Windows;

/// <summary>Steam がどこに入っているかを調べる．</summary>
public static class SteamPathLocator
{
    /// <summary>
    /// レジストリ（<c>HKCU\Software\Valve\Steam</c> の <c>SteamPath</c>）から Steam の場所を読む．
    /// Steam が入っていない・読めないときは null．
    /// </summary>
    public static string? TryGetSteamPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("SteamPath") is string { Length: > 0 } path && !string.IsNullOrWhiteSpace(path) ? path : null;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
