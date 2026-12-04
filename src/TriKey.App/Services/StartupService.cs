using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using TriKey.Core;

namespace TriKey.App.Services;

internal static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static string GetShortcutPath()
    {
        var folder = Environment.GetFolderPath(
            Environment.SpecialFolder.Startup,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrWhiteSpace(folder))
            throw new IOException("Windows Startup folder path is unavailable.");
        return Path.Combine(folder, StartupManager.ShortcutFileName);
    }

    public static StartupMethod SetEnabled(bool enabled)
    {
        var exePath = StartupManager.ResolveExecutablePath(Environment.ProcessPath, AppContext.BaseDirectory);
        return StartupManager.SetEnabled(
            enabled,
            exePath,
            WriteRegistry,
            DeleteRegistry,
            ReadRegistry,
            WriteShortcut,
            DeleteShortcut);
    }

    public static StartupMethod GetCurrentMethod() =>
        StartupManager.GetMethod(HasRegistryEntry, () => File.Exists(GetShortcutPath()));

    private static string? ReadRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(StartupManager.AppValueName) as string;
    }

    private static bool HasRegistryEntry() => !string.IsNullOrWhiteSpace(ReadRegistry());

    private static void WriteRegistry(string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath)
            ?? throw new IOException("Unable to open HKCU Run registry key.");
        key.SetValue(StartupManager.AppValueName, $"\"{exePath}\"");
    }

    private static void DeleteRegistry()
    {
        // Check read-only first so ACL-protected Run keys don't throw on Save when TriKey isn't registered.
        if (!HasRegistryEntry()) return;
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(StartupManager.AppValueName, throwOnMissingValue: false);
    }

    private static void WriteShortcut(string exePath)
    {
        var linkPath = GetShortcutPath();
        var dir = Path.GetDirectoryName(linkPath)
            ?? throw new IOException("Windows Startup folder path is invalid.");
        Directory.CreateDirectory(dir);

        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(exePath);
            link.SetWorkingDirectory(Path.GetDirectoryName(exePath) ?? "");
            link.SetDescription("TriKey 3-in-1 IME");
            link.SetIconLocation(exePath, 0);
            ((IPersistFile)link).Save(linkPath, fRemember: true);
        }
        finally
        {
            if (Marshal.IsComObject(link)) Marshal.ReleaseComObject(link);
        }
    }

    private static void DeleteShortcut()
    {
        var path = GetShortcutPath();
        if (File.Exists(path)) File.Delete(path);
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
