using Microsoft.Win32;
using System.IO;

namespace AutoTotal;

internal static class Autorun
{
    private const string RunKeyPath = "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run";
    private const string AutorunValueName = "AutoTotal";
    private const string AutorunCommand = "AutoTotal.exe /autorun";

    public static void Add()
    {
        using RegistryKey run = OpenRunKey(writable: true);
        run.SetValue(AutorunValueName, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, AutorunCommand));
    }

    public static void Remove()
    {
        using RegistryKey run = OpenRunKey(writable: true);
        run.DeleteValue(AutorunValueName, false);
    }

    public static bool Exists()
    {
        using RegistryKey run = OpenRunKey(writable: false);
        return !string.IsNullOrEmpty(run.GetValue(AutorunValueName) as string);
    }

    private static RegistryKey OpenRunKey(bool writable)
    {
        return Registry.CurrentUser.OpenSubKey(RunKeyPath, writable)!;
    }
}

internal static class Blocker
{
    private const string ZoneIdentifierSuffix = ":Zone.Identifier:$DATA";
    private const string ZoneTransferData = "[ZoneTransfer]\nZoneId=4";

    public static void Block(string path)
    {
        File.WriteAllText(path + ZoneIdentifierSuffix, ZoneTransferData);
    }

    public static void Unblock(string path)
    {
        File.Delete(path + ZoneIdentifierSuffix);
    }
}
