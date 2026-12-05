using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using TriKey.Core;

namespace TriKey.App.Services;

internal static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string TaskName = "TriKey_AdminStartup";
    public const string RunAsAdminArg = "--run-as-admin";
    public const string RestartingArg = "--restarting";

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool RestartAsAdmin(string? extraArgs = null)
    {
        var exePath = StartupManager.ResolveExecutablePath(Compat.GetProcessPath(), AppContext.BaseDirectory);
        if (string.IsNullOrWhiteSpace(exePath)) return false;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = extraArgs ?? string.Empty,
                UseShellExecute = true,
                Verb = "runas",
            });
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // User cancelled UAC prompt.
            return false;
        }
    }

    private static string GetShortcutPath()
    {
        var folder = Environment.GetFolderPath(
            Environment.SpecialFolder.Startup,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrWhiteSpace(folder))
            throw new IOException("Windows Startup folder path is unavailable.");
        return Path.Combine(folder, StartupManager.ShortcutFileName);
    }

    public static StartupMethod SetEnabled(bool enabled, bool runAsAdmin = false, bool bypassUac = false)
    {
        var exePath = StartupManager.ResolveExecutablePath(Compat.GetProcessPath(), AppContext.BaseDirectory);
        if (!enabled)
        {
            DeleteScheduledTask();
            return StartupManager.SetEnabled(
                false,
                exePath,
                p => WriteRegistry(p, string.Empty),
                DeleteRegistry,
                ReadRegistry,
                p => WriteShortcut(p, string.Empty),
                DeleteShortcut);
        }

        if (runAsAdmin && bypassUac)
        {
            if (string.IsNullOrWhiteSpace(exePath))
                throw new InvalidOperationException("TriKey executable path could not be resolved for Windows startup.");

            // Avoid launching twice if Registry or Startup shortcut existed previously.
            StartupManager.SetEnabled(
                false,
                exePath,
                p => WriteRegistry(p, string.Empty),
                DeleteRegistry,
                ReadRegistry,
                p => WriteShortcut(p, string.Empty),
                DeleteShortcut);

            CreateScheduledTask(exePath);
            return StartupMethod.Registry;
        }

        DeleteScheduledTask();
        var args = runAsAdmin ? RunAsAdminArg : string.Empty;
        return StartupManager.SetEnabled(
            true,
            exePath,
            p => WriteRegistry(p, args),
            DeleteRegistry,
            ReadRegistry,
            p => WriteShortcut(p, args),
            DeleteShortcut);
    }

    public static StartupMethod GetCurrentMethod()
    {
        if (HasScheduledTask()) return StartupMethod.Registry;
        return StartupManager.GetMethod(HasRegistryEntry, () => File.Exists(GetShortcutPath()));
    }

    private static string? ReadRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(StartupManager.AppValueName) as string;
    }

    private static bool HasRegistryEntry() => !string.IsNullOrWhiteSpace(ReadRegistry());

    private static void WriteRegistry(string exePath, string args)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath)
            ?? throw new IOException("Unable to open HKCU Run registry key.");
        var value = string.IsNullOrWhiteSpace(args) ? $"\"{exePath}\"" : $"\"{exePath}\" {args}";
        key.SetValue(StartupManager.AppValueName, value);
    }

    private static void DeleteRegistry()
    {
        // Check read-only first so ACL-protected Run keys don't throw on Save when TriKey isn't registered.
        if (!HasRegistryEntry()) return;
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(StartupManager.AppValueName, throwOnMissingValue: false);
    }

    private static void WriteShortcut(string exePath, string args)
    {
        var linkPath = GetShortcutPath();
        var dir = Path.GetDirectoryName(linkPath)
            ?? throw new IOException("Windows Startup folder path is invalid.");
        Directory.CreateDirectory(dir);

        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(exePath);
            if (!string.IsNullOrWhiteSpace(args)) link.SetArguments(args);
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

    private static bool HasScheduledTask()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{TaskName}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            proc?.WaitForExit(3000);
            return proc?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void CreateScheduledTask(string exePath)
    {
        var args = $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /RL HIGHEST /F";
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }) ?? throw new IOException("Unable to start schtasks.exe.");
        proc.WaitForExit(5000);
        if (proc.ExitCode != 0)
        {
            var err = proc.StandardError.ReadToEnd().Trim();
            throw new UnauthorizedAccessException(string.IsNullOrEmpty(err)
                ? "Administrator privileges are required to create the startup task."
                : err);
        }
    }

    private static void DeleteScheduledTask()
    {
        if (!HasScheduledTask()) return;
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Delete /TN \"{TaskName}\" /F",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            proc?.WaitForExit(3000);
        }
        catch
        {
            // Best-effort cleanup.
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
