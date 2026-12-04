namespace TriKey.Core;

public enum StartupMethod { Disabled, Registry, StartupFolder }

public static class StartupManager
{
    public const string AppValueName = "TriKey";
    public const string ShortcutFileName = "TriKey.lnk";

    /// <summary>
    /// Resolves the executable path to register at startup, avoiding registering dotnet.exe when launched via `dotnet run`.
    /// </summary>
    public static string? ResolveExecutablePath(string? processPath, string baseDirectory)
    {
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            var fileName = Path.GetFileName(processPath);
            if (!string.Equals(fileName, "dotnet.exe", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                return File.Exists(processPath) ? Path.GetFullPath(processPath) : null;
            }
        }

        if (!string.IsNullOrWhiteSpace(baseDirectory))
        {
            var candidate = Path.Combine(baseDirectory, UpdateService.ExeName);
            if (File.Exists(candidate)) return Path.GetFullPath(candidate);
        }

        return null;
    }

    public static StartupMethod SetEnabled(
        bool enabled,
        string? exePath,
        Action<string> writeRegistry,
        Action deleteRegistry,
        Func<string?> readRegistry,
        Action<string> writeShortcut,
        Action deleteShortcut)
    {
        if (!enabled)
        {
            Exception? firstError = null;
            try { deleteRegistry(); }
            catch (Exception ex) when (IsAccessOrIo(ex)) { firstError = ex; }

            try { deleteShortcut(); }
            catch (Exception ex) when (IsAccessOrIo(ex)) { firstError ??= ex; }

            if (firstError is not null) throw firstError;
            return StartupMethod.Disabled;
        }

        if (string.IsNullOrWhiteSpace(exePath))
            throw new InvalidOperationException("TriKey executable path could not be resolved for Windows startup.");

        try
        {
            writeRegistry(exePath!);
            // Avoid launching twice if a fallback shortcut existed previously.
            try { deleteShortcut(); }
            catch (Exception ex) when (IsAccessOrIo(ex)) { }
            return StartupMethod.Registry;
        }
        catch (Exception regEx) when (IsAccessOrIo(regEx))
        {
            string? existingReg = null;
            try { existingReg = readRegistry(); }
            catch (Exception ex) when (IsAccessOrIo(ex)) { }

            if (!string.IsNullOrWhiteSpace(existingReg)
                && !string.Equals(existingReg!.Trim('"'), exePath, StringComparison.OrdinalIgnoreCase))
            {
                try { deleteRegistry(); }
                catch (Exception delEx) when (IsAccessOrIo(delEx))
                {
                    throw new AggregateException(
                        "Registry startup points to another path and cannot be updated.",
                        regEx, delEx);
                }
            }

            try
            {
                writeShortcut(exePath!);
                return StartupMethod.StartupFolder;
            }
            catch (Exception lnkEx)
            {
                throw new AggregateException(
                    "Unable to configure Windows startup via Registry or Startup folder.",
                    regEx, lnkEx);
            }
        }
    }

    public static StartupMethod GetMethod(Func<bool> hasRegistry, Func<bool> hasShortcut)
    {
        try { if (hasRegistry()) return StartupMethod.Registry; }
        catch (Exception ex) when (IsAccessOrIo(ex)) { }

        try { if (hasShortcut()) return StartupMethod.StartupFolder; }
        catch (Exception ex) when (IsAccessOrIo(ex)) { }

        return StartupMethod.Disabled;
    }

    private static bool IsAccessOrIo(Exception ex) =>
        ex is UnauthorizedAccessException or System.Security.SecurityException or IOException;
}
