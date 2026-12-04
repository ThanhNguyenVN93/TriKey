using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using TriKey.App.Native;
using TriKey.Core;
using static TriKey.App.Native.NativeMethods;

namespace TriKey.App.Services;

public sealed class ImeController : IDisposable
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const int VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12, VkCapital = 0x14, VkSpace = 0x20,
        VkUp = 0x26, VkDown = 0x28, VkZ = 0x5A, VkLWin = 0x5B, VkRWin = 0x5C;

    private readonly ConfigManager _configManager = new();
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly LowLevelKeyboardProc _proc;     // field keeps the delegate alive for the hook
    private readonly DispatcherTimer _timer;
    private readonly HashSet<uint> _swallowed = [];
    private IntPtr _hook;
    private IntPtr _typingWindow;
    private HwndSource? _clipboardWindow;
    private DispatcherTimer? _clipboardRestoreTimer;
    private string? _savedClipboardText;
    private uint _lastPasteSeq;
    private static readonly uint FmtExcludeMonitor = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint FmtHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint FmtCloud = RegisterClipboardFormat("CanUploadToCloudClipboard");
    private string? _lastProcess;
    private bool _chordArmed;
    private uint _hotkeyHeldVk;
    private volatile bool _disposed;
    private int _beepActive;
    private int _pendingBeepFrequency;
    private string _preedit = "";

    public ImeController()
    {
        Config = _configManager.Load();
        Router = new ModeRouter(Config);
        Vietnamese = new VietnameseEngine(Config.Vi, Config.Macros);
        var userDb = Path.Combine(Path.GetDirectoryName(_configManager.ConfigPath)!, "userdb.json");
        Chinese = new ChineseEngine(Config.Zh, userDb);
        Router.ModeChanged += mode =>
        {
            if (!_disposed && Config.BeepOnModeSwitch)
                TriggerBeep(mode switch { InputMode.VI => 900, InputMode.ZH => 1200, _ => 600 });
            ResetEngines();
            _dispatcher.BeginInvoke(() => { if (!_disposed) ModeChanged?.Invoke(); });
        };
        _proc = HookCallback;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => PollForeground();
    }

    public AppConfig Config { get; }
    public ModeRouter Router { get; }
    public VietnameseEngine Vietnamese { get; }
    public ChineseEngine Chinese { get; }

    /// <summary>The last foreground window belonging to another process.</summary>
    public IntPtr LastExternalWindow { get; private set; }

    public event Action? ModeChanged;
    public event Action? ConfigChanged;
    /// <summary>Null hides the candidate window.</summary>
    public event Action<EngineResult?>? CandidatesChanged;

    public string T(string key) => TriKey.Core.Localization.Get(key, Config.Language);

    public void Start()
    {
        if (_disposed || _hook != IntPtr.Zero) return;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        _timer.Start();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _clipboardRestoreTimer?.Stop();
        _savedClipboardText = null;
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _clipboardWindow?.Dispose();
        _clipboardWindow = null;
    }

    private void TriggerBeep(int frequency)
    {
        Volatile.Write(ref _pendingBeepFrequency, frequency);
        if (Interlocked.CompareExchange(ref _beepActive, 1, 0) != 0) return;
        _ = Task.Run(() =>
        {
            while (true)
            {
                try
                {
                    while (!_disposed)
                    {
                        var freq = Interlocked.Exchange(ref _pendingBeepFrequency, 0);
                        if (freq == 0) break;
                        try { Console.Beep(freq, 40); } catch { }
                    }
                }
                finally
                {
                    Volatile.Write(ref _beepActive, 0);
                }
                if (_disposed || Volatile.Read(ref _pendingBeepFrequency) == 0
                    || Interlocked.CompareExchange(ref _beepActive, 1, 0) != 0)
                    break;
            }
        });
    }

    public void SaveConfig()
    {
        try
        {
            _configManager.Save(Config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(ex);
        }
        ConfigChanged?.Invoke();
    }

    public void SetStartWithWindows(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            if (string.IsNullOrEmpty(Environment.ProcessPath))
                throw new InvalidOperationException("Process path is unavailable.");
            key.SetValue("TriKey", $"\"{Environment.ProcessPath}\"");
        }
        else key.DeleteValue("TriKey", throwOnMissingValue: false);
        Config.StartWithWindows = enabled;
    }

    public void ResetEngines()
    {
        Vietnamese.Reset();
        Chinese.Reset();
        Chinese.SetExpanded(false);
        Publish(null);
    }

    // ---- candidate actions ----

    public void SelectCandidate(int absoluteIndex) => Apply(Chinese.SelectCandidate(absoluteIndex));

    public void SetExpanded(bool expanded) => Publish(Chinese.SetExpanded(expanded));

    public void ChangePage(int delta) =>
        Apply(Chinese.ProcessKey(new KeyEvent(delta < 0 ? 0x21 : 0x22, '\0')));

    public void PinCandidate(CandidateItem item, bool expanded)
    {
        Chinese.PinCandidate(item.Text, item.Pinyin);
        SetExpanded(expanded);
    }

    public void DeleteCandidate(CandidateItem item, bool expanded)
    {
        Chinese.DeleteCandidate(item.Text, item.Pinyin);
        SetExpanded(expanded);
    }

    // ---- output ----

    public void SendText(string text, int backspaces = 0)
    {
        if (Config.Vi.UseClipboardForUnicode && Router.CurrentMode == InputMode.VI
            && !Down(VkMenu) && !Down(VkLWin) && !Down(VkRWin))
        {
            var bodyEnd = text.Length;
            while (bodyEnd > 0 && text[bodyEnd - 1] is '\r' or '\n' or '\t') bodyEnd--;
            var body = bodyEnd == text.Length ? text : text[..bodyEnd];
            if (body.Any(c => c > 0x7F) && TrySetClipboardText(body))
            {
                SendPasteWithBackspaces(backspaces, text.AsSpan(bodyEnd));
                return;
            }
        }

        var inputs = new List<INPUT>((backspaces + text.Length) * 2);
        for (var i = 0; i < backspaces; i++) AddKey(inputs, 0x08, 0, 0);
        foreach (var c in text)
        {
            if (c == '\r') continue;
            if (c == '\n') AddKey(inputs, 0x0D, 0, 0);
            else if (c == '\t') AddKey(inputs, 0x09, 0, 0);
            else AddKey(inputs, 0, c, KEYEVENTF_UNICODE);
        }
        Send(inputs);
    }

    private static void Send(List<INPUT> inputs)
    {
        if (inputs.Count > 0) SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<INPUT>());
    }

    private bool TrySetClipboardText(string text)
    {
        if (_disposed || !_dispatcher.CheckAccess()) return false;
        _clipboardWindow ??= new HwndSource(new HwndSourceParameters("TriKeyClipboard") { ParentWindow = HWND_MESSAGE });
        var hwnd = _clipboardWindow.Handle;
        if (hwnd == IntPtr.Zero) return false;

        // Allocate all native clipboard blocks before opening/emptying the clipboard.
        var hText = AllocUnicodeText(text);
        if (hText == IntPtr.Zero) return false;
        var hMonitor = FmtExcludeMonitor != 0 ? AllocDword(1) : IntPtr.Zero;
        var hHistory = FmtHistory != 0 ? AllocDword(0) : IntPtr.Zero;
        var hCloud = FmtCloud != 0 ? AllocDword(0) : IntPtr.Zero;

        var opened = false;
        try
        {
            if (!OpenClipboard(hwnd)) return false;
            opened = true;

            // Preserve user's existing text once across a rapid typing burst.
            if (_clipboardRestoreTimer is null || !_clipboardRestoreTimer.IsEnabled)
                _savedClipboardText = ReadClipboardTextUnlocked();

            if (!EmptyClipboard()) return false;
            if (SetClipboardData(CF_UNICODETEXT, hText) == IntPtr.Zero) return false;
            hText = IntPtr.Zero; // ownership transferred to Windows

            TransferExclusionFormat(FmtExcludeMonitor, ref hMonitor);
            TransferExclusionFormat(FmtHistory, ref hHistory);
            TransferExclusionFormat(FmtCloud, ref hCloud);
            return true;
        }
        finally
        {
            if (opened)
            {
                _lastPasteSeq = GetClipboardSequenceNumber();
                CloseClipboard();
            }
            FreeIfOwned(hText);
            FreeIfOwned(hMonitor);
            FreeIfOwned(hHistory);
            FreeIfOwned(hCloud);

            if (opened && _savedClipboardText is not null && !_disposed)
            {
                _clipboardRestoreTimer ??= CreateClipboardRestoreTimer();
                _clipboardRestoreTimer.Stop();
                _clipboardRestoreTimer.Start();
            }
        }
    }

    private DispatcherTimer CreateClipboardRestoreTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var saved = _savedClipboardText;
            _savedClipboardText = null;
            if (saved is null || _disposed || GetClipboardSequenceNumber() != _lastPasteSeq) return;
            RestoreClipboardText(saved);
        };
        return timer;
    }

    private void RestoreClipboardText(string text)
    {
        if (_clipboardWindow?.Handle is not { } hwnd || hwnd == IntPtr.Zero) return;
        var hText = AllocUnicodeText(text);
        if (hText == IntPtr.Zero) return;
        var hMonitor = FmtExcludeMonitor != 0 ? AllocDword(1) : IntPtr.Zero;
        var hHistory = FmtHistory != 0 ? AllocDword(0) : IntPtr.Zero;
        var hCloud = FmtCloud != 0 ? AllocDword(0) : IntPtr.Zero;
        var opened = false;
        try
        {
            if (!OpenClipboard(hwnd)) return;
            opened = true;
            if (!EmptyClipboard()) return;
            if (SetClipboardData(CF_UNICODETEXT, hText) == IntPtr.Zero) return;
            hText = IntPtr.Zero;
            TransferExclusionFormat(FmtExcludeMonitor, ref hMonitor);
            TransferExclusionFormat(FmtHistory, ref hHistory);
            TransferExclusionFormat(FmtCloud, ref hCloud);
        }
        finally
        {
            if (opened) CloseClipboard();
            FreeIfOwned(hText);
            FreeIfOwned(hMonitor);
            FreeIfOwned(hHistory);
            FreeIfOwned(hCloud);
        }
    }

    private static string? ReadClipboardTextUnlocked()
    {
        var handle = GetClipboardData(CF_UNICODETEXT);
        if (handle == IntPtr.Zero) return null;
        var ptr = GlobalLock(handle);
        if (ptr == IntPtr.Zero) return null;
        try
        {
            return Marshal.PtrToStringUni(ptr);
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static IntPtr AllocUnicodeText(string text)
    {
        var byteCount = checked((nuint)((text.Length + 1) * sizeof(char)));
        var hGlobal = GlobalAlloc(GMEM_MOVEABLE, byteCount);
        if (hGlobal == IntPtr.Zero) return IntPtr.Zero;
        var ptr = GlobalLock(hGlobal);
        if (ptr == IntPtr.Zero) { GlobalFree(hGlobal); return IntPtr.Zero; }
        try
        {
            Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length);
            Marshal.WriteInt16(ptr, text.Length * sizeof(char), 0);
            return hGlobal;
        }
        finally
        {
            GlobalUnlock(hGlobal);
        }
    }

    private static IntPtr AllocDword(int value)
    {
        var hGlobal = GlobalAlloc(GMEM_MOVEABLE, (nuint)sizeof(int));
        if (hGlobal == IntPtr.Zero) return IntPtr.Zero;
        var ptr = GlobalLock(hGlobal);
        if (ptr == IntPtr.Zero) { GlobalFree(hGlobal); return IntPtr.Zero; }
        try
        {
            Marshal.WriteInt32(ptr, value);
            return hGlobal;
        }
        finally
        {
            GlobalUnlock(hGlobal);
        }
    }

    private static void TransferExclusionFormat(uint format, ref IntPtr handle)
    {
        if (format != 0 && handle != IntPtr.Zero && SetClipboardData(format, handle) != IntPtr.Zero)
            handle = IntPtr.Zero;
    }

    private static void FreeIfOwned(IntPtr handle)
    {
        if (handle != IntPtr.Zero) GlobalFree(handle);
    }

    private static void SendPasteWithBackspaces(int backspaces, ReadOnlySpan<char> trailing)
    {
        // A held Shift (typing capitals) would turn Backspace / Ctrl+V into Shift+Backspace / Ctrl+Shift+V.
        var shift = new[] { 0xA0, 0xA1 }.Where(Down).Select(vk => (ushort)vk).ToList();
        if (shift.Count == 0 && Down(VkShift)) shift.Add(VkShift);
        var ctrl = Down(VkControl);
        var inputs = new List<INPUT>((shift.Count + backspaces + 3 + trailing.Length) * 2);
        foreach (var vk in shift) inputs.Add(Key(vk, 0, KEYEVENTF_KEYUP));
        for (var i = 0; i < backspaces; i++) AddKey(inputs, 0x08, 0, 0);
        if (!ctrl) inputs.Add(Key(VkControl, 0, 0));
        AddKey(inputs, 0x56, 0, 0);
        if (!ctrl) inputs.Add(Key(VkControl, 0, KEYEVENTF_KEYUP));
        foreach (var vk in shift) inputs.Add(Key(vk, 0, 0));
        foreach (var c in trailing)
        {
            if (c == '\n') AddKey(inputs, 0x0D, 0, 0);
            else if (c == '\t') AddKey(inputs, 0x09, 0, 0);
        }
        Send(inputs);
    }

    private static INPUT Key(ushort vk, ushort scan, uint flags) => new()
    {
        type = INPUT_KEYBOARD,
        u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = InjectedTag } },
    };

    private static void AddKey(List<INPUT> list, ushort vk, ushort scan, uint flags)
    {
        foreach (var up in new[] { 0u, KEYEVENTF_KEYUP })
            list.Add(Key(vk, scan, flags | up));
    }

    /// <summary>Inserts text into the application the user was last working in.</summary>
    public async void InsertIntoLastWindow(string text)
    {
        try
        {
            ResetEngines();
            if (LastExternalWindow == IntPtr.Zero) return;
            if (GetForegroundWindow() != LastExternalWindow)
            {
                SetForegroundWindow(LastExternalWindow);
                await Task.Delay(60);
                // Never type into a window other than the intended one.
                if (_disposed || GetForegroundWindow() != LastExternalWindow) return;
            }
            SendText(text);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    // ---- hook ----

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0)
            {
                var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                if (data.dwExtraInfo != InjectedTag)
                {
                    var message = (int)wParam;
                    if (message is WM_KEYDOWN or WM_SYSKEYDOWN)
                    {
                        if (OnKeyDown(data))
                        {
                            _swallowed.Add(data.vkCode);
                            return 1;
                        }
                        _swallowed.Remove(data.vkCode);
                    }
                    else if (message is WM_KEYUP or WM_SYSKEYUP && OnKeyUp(data))
                    {
                        return 1;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // An exception escaping a hook callback would kill the process.
            Debug.WriteLine(ex);
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static bool IsCtrlKey(uint vk) => vk is VkControl or 0xA2 or 0xA3;
    private static bool IsShiftKey(uint vk) => vk is VkShift or 0xA0 or 0xA1;
    private static bool IsModifier(uint vk) =>
        IsCtrlKey(vk) || IsShiftKey(vk) || vk is VkMenu or 0xA4 or 0xA5 or VkCapital or VkLWin or VkRWin;

    private bool OnKeyUp(KBDLLHOOKSTRUCT data)
    {
        if (data.vkCode == _hotkeyHeldVk) _hotkeyHeldVk = 0;
        if (_chordArmed && (IsCtrlKey(data.vkCode) || IsShiftKey(data.vkCode)))
        {
            _chordArmed = false;
            Router.Cycle();
        }
        return _swallowed.Remove(data.vkCode);
    }

    private bool OnKeyDown(KBDLLHOOKSTRUCT data)
    {
        var vk = data.vkCode;
        bool ctrl = Down(VkControl), shift = Down(VkShift), alt = Down(VkMenu), win = Down(VkLWin) || Down(VkRWin);

        if (Config.Hotkey == "Ctrl+Shift")
        {
            if (IsCtrlKey(vk) || IsShiftKey(vk))
                _chordArmed = !alt && !win && ((IsCtrlKey(vk) && shift) || (IsShiftKey(vk) && ctrl));
            else
                _chordArmed = false;
        }
        else if ((Config.Hotkey == "Ctrl+Space" && vk == VkSpace && ctrl && !alt && !shift && !win)
                 || (Config.Hotkey == "Alt+Z" && vk == VkZ && alt && !ctrl && !shift && !win))
        {
            if (_hotkeyHeldVk != vk)
            {
                _hotkeyHeldVk = vk;
                Router.Cycle();   // ignore auto-repeat
            }
            return true;
        }

        if (IsModifier(vk)) return false;

        var window = GetForegroundWindow();
        var clicked = (GetAsyncKeyState(0x01) & 1) != 0;
        if (window != _typingWindow)
        {
            _typingWindow = window;
            _swallowed.Clear();
            _hotkeyHeldVk = 0;
            _chordArmed = false;
            ResetEngines();
        }
        else if (clicked) Vietnamese.Reset();   // the caret may have moved

        if (win)
        {
            ResetEngines();
            return false;
        }

        if (Router.CurrentMode == InputMode.ZH && _preedit.Length > 0 && !ctrl && !alt && !shift && vk is VkUp or VkDown)
        {
            SetExpanded(vk == VkDown);
            return true;
        }

        var key = new KeyEvent((int)vk, ToChar(data, window, shift, ctrl, alt), shift, ctrl, alt);
        var result = Router.CurrentMode switch
        {
            InputMode.VI => Vietnamese.ProcessKey(key),
            InputMode.ZH => Chinese.ProcessKey(key),
            _ => Vietnamese.ProcessMacroOnly(key),
        };
        Apply(result);
        return result.Handled;
    }

    private void Apply(EngineResult result)
    {
        if (!result.Handled) return;
        if (result.BackspaceCount > 0 || result.CommitText.Length > 0) SendText(result.CommitText, result.BackspaceCount);
        if (Router.CurrentMode != InputMode.ZH) return;
        // Swallowed keys that changed nothing carry a preedit but no candidates; keep the current list.
        if (result.TotalCandidates == 0 && result.Preedit.Length > 0 && result.Preedit == _preedit) return;
        if (result.Preedit.Length == 0) Chinese.SetExpanded(false);
        Publish(result.Preedit.Length > 0 ? result : null);
    }

    private void Publish(EngineResult? result)
    {
        var preedit = result?.Preedit ?? "";
        if (preedit.Length == 0 && _preedit.Length == 0) return;
        _preedit = preedit;
        var view = preedit.Length > 0 ? result : null;
        _dispatcher.BeginInvoke(() => { if (!_disposed) CandidatesChanged?.Invoke(view); });
    }

    private static char ToChar(KBDLLHOOKSTRUCT data, IntPtr window, bool shift, bool ctrl, bool alt)
    {
        if (ctrl || alt) return '\0';
        var state = new byte[256];
        // The hook runs before the key state is updated for this thread; build a clean state without stale Ctrl/Alt bits.
        state[VkShift] = (byte)(shift ? 0x80 : 0);
        state[VkCapital] = (byte)(GetKeyState(VkCapital) & 1);
        state[0x90] = (byte)(GetKeyState(0x90) & 1); // VK_NUMLOCK
        var layout = GetKeyboardLayout(GetWindowThreadProcessId(window, out _));
        var buffer = new char[8];
        // Flag 4: do not disturb the keyboard state (dead keys).
        return ToUnicodeEx(data.vkCode, data.scanCode, state, buffer, buffer.Length, 4, layout) == 1 ? buffer[0] : '\0';
    }

    // ---- foreground app / caret ----

    private void PollForeground()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return;
        GetWindowThreadProcessId(window, out var pid);
        if (pid == Environment.ProcessId) return;
        LastExternalWindow = window;
        var name = ProcessName(pid);
        if (name is null || string.Equals(name, _lastProcess, StringComparison.OrdinalIgnoreCase)) return;
        _lastProcess = name;
        Router.OnForegroundAppChanged(name);
    }

    private static string? ProcessName(uint pid)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            var size = (uint)buffer.Capacity;
            return QueryFullProcessImageName(process, 0, buffer, ref size) ? Path.GetFileName(buffer.ToString()) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>Screen position (physical pixels) just below the caret.</summary>
    public static Point GetCaretScreenPoint()
    {
        var window = GetForegroundWindow();
        if (window != IntPtr.Zero)
        {
            var thread = GetWindowThreadProcessId(window, out _);
            var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
            if (GetGUIThreadInfo(thread, ref info) && info.hwndCaret != IntPtr.Zero
                && (info.rcCaret.Left != 0 || info.rcCaret.Top != 0 || info.rcCaret.Right != 0 || info.rcCaret.Bottom != 0))
            {
                var point = new POINT { X = info.rcCaret.Left, Y = info.rcCaret.Bottom };
                if (ClientToScreen(info.hwndCaret, ref point)) return new Point(point.X, point.Y + 4);
            }
        }
        GetCursorPos(out var cursor);
        if (window != IntPtr.Zero && GetWindowRect(window, out var r)
            && (cursor.X < r.Left || cursor.X > r.Right || cursor.Y < r.Top || cursor.Y > r.Bottom))
            return new Point(r.Left + 40, r.Bottom - 120);
        return new Point(cursor.X, cursor.Y + 20);
    }
}
