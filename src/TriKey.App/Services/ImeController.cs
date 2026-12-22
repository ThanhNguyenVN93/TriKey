using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Interop;
using System.Windows.Threading;
using TriKey.App.Native;
using TriKey.Core;
using static TriKey.App.Native.NativeMethods;

namespace TriKey.App.Services;

public sealed class ImeController : IDisposable
{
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
    private IntPtr _suggestWindow;
    private bool _suggestWindowMatches;
    private IntPtr _macroWindow;
    private bool _macroSuppressed;
    private IntPtr _terminalWindow;
    private bool _isTerminalWindow;
    private readonly VimModeTracker _vimTracker = new();
    private bool _ctrlTapArmed;
    private IntPtr _uiaWindow;
    private Point? _uiaCaret;
    private int _uiaInFlight;
    private long _uiaSeq;
    private readonly RetypeBuffer _retypeBuffer = new();
    private (int BackspaceCount, string Replacement)? _pendingRetype;
    private volatile bool _isPasswordField;
    private IntPtr _passwordWindow;
    private int _passwordInFlight;

    public ImeController()
    {
        Config = _configManager.Load();
        Router = new ModeRouter(Config);
        Vietnamese = new VietnameseEngine(Config.Vi, Config.Macros);
        var userDb = Path.Combine(Path.GetDirectoryName(_configManager.ConfigPath)!, "userdb.json");
        _userDbPath = userDb;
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

    private readonly string _userDbPath;
    private ChineseEngine? _chinese;

    public AppConfig Config { get; }
    public ModeRouter Router { get; }
    public VietnameseEngine Vietnamese { get; }
    public ChineseEngine Chinese => _chinese ??= new ChineseEngine(Config.Zh, _userDbPath);

    public void UnloadChineseIfDisabled()
    {
        if (!Config.EnableChinese && _chinese is not null)
        {
            _chinese = null;
            TrimMemory();
        }
    }

    public static void TrimMemory()
    {
        try
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
            using var proc = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(proc.Handle, (IntPtr)(-1), (IntPtr)(-1));
        }
        catch
        {
            // Best-effort memory trim.
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    /// <summary>The last foreground window belonging to another process.</summary>
    public IntPtr LastExternalWindow { get; private set; }

    public event Action? ModeChanged;
    public event Action? ConfigChanged;
    /// <summary>Null hides the candidate window.</summary>
    public event Action<EngineResult?>? CandidatesChanged;
    public event Action? CaretUpdated;
    public event Action? QuickToolsRequested;
    public event Action? SettingsRequested;

    public bool SuspendComposition { get; set; }

    public void AddRecentQuickItem(string item)
    {
        if (string.IsNullOrEmpty(item)) return;
        var recent = Config.RecentQuickItems;
        recent.Remove(item);
        recent.Insert(0, item);
        if (recent.Count > 16) recent.RemoveRange(16, recent.Count - 16);
        SaveConfig();
    }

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

    private static void PlayTone(int frequency, int durationMs)
    {
        const int sampleRate = 8000;
        var samples = sampleRate * durationMs / 1000;
        using var ms = new MemoryStream(44 + samples * 2);
        using var bw = new BinaryWriter(ms);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + samples * 2);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        bw.Write(samples * 2);
        for (int i = 0; i < samples; i++)
        {
            var t = 2.0 * Math.PI * frequency * i / sampleRate;
            var env = i < 40 ? i / 40.0 : (i > samples - 40 ? (samples - i) / 40.0 : 1.0);
            bw.Write((short)(Math.Sin(t) * 6000 * env));
        }
        ms.Position = 0;
        using var player = new System.Media.SoundPlayer(ms);
        player.PlaySync();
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
                        try { PlayTone(freq, 45); } catch { }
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

    public void SetStartWithWindows(bool enabled, bool runAsAdmin = false, bool bypassUac = false)
    {
        StartupService.SetEnabled(enabled, runAsAdmin, bypassUac);
        Config.StartWithWindows = enabled;
        Config.RunAsAdmin = runAsAdmin;
        Config.BypassUacOnStartup = bypassUac;
    }

    public StartupMethod GetStartupMethod() => StartupService.GetCurrentMethod();

    public void ResetEngines()
    {
        if (_disposed) return;
        _suggestWindow = IntPtr.Zero;
        _macroWindow = IntPtr.Zero;
        _terminalWindow = IntPtr.Zero;
        _vimTracker.Reset();
        _ctrlTapArmed = false;
        _uiaWindow = IntPtr.Zero;
        _uiaCaret = null;
        _retypeBuffer.Clear();
        _pendingRetype = null;
        Interlocked.Increment(ref _uiaSeq);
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
        // Space + Backspace dismisses inline autocomplete, so the real backspaces hit typed characters.
        var fixSuggest = backspaces > 0 && Config.Vi.FixBrowserSuggest && Router.CurrentMode == InputMode.VI
            && ForegroundIsBrowserOrExcel();

        if (Config.Vi.UseClipboardForUnicode && Router.CurrentMode == InputMode.VI
            && !Down(VkMenu) && !Down(VkLWin) && !Down(VkRWin))
        {
            var bodyEnd = text.Length;
            while (bodyEnd > 0 && text[bodyEnd - 1] is '\r' or '\n' or '\t') bodyEnd--;
            var body = bodyEnd == text.Length ? text : text[..bodyEnd];
            if (body.Any(c => c > 0x7F) && TrySetClipboardText(body))
            {
                SendPasteWithBackspaces(backspaces, text.Substring(bodyEnd), fixSuggest);
                return;
            }
        }

        var canCancelSuggest = fixSuggest && !Down(VkControl) && !Down(VkMenu) && !Down(VkLWin) && !Down(VkRWin);
        var shift = canCancelSuggest ? HeldShiftKeys() : [];
        var inputs = new List<INPUT>((shift.Count + backspaces + text.Length + 2) * 2);
        foreach (var vk in shift) inputs.Add(Key(vk, 0, KEYEVENTF_KEYUP));
        if (canCancelSuggest) AddSuggestCancel(inputs);
        for (var i = 0; i < backspaces; i++) AddKey(inputs, 0x08, 0, 0);
        foreach (var vk in shift) inputs.Add(Key(vk, 0, 0));
        foreach (var c in text)
        {
            if (c == '\r') continue;
            if (c == '\n') AddKey(inputs, 0x0D, 0, 0);
            else if (c == '\t') AddKey(inputs, 0x09, 0, 0);
            else AddKey(inputs, 0, c, KEYEVENTF_UNICODE);
        }
        Send(inputs);
    }

    private bool ForegroundIsTerminalProcess()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return false;
        if (window == _terminalWindow) return _isTerminalWindow;
        GetWindowThreadProcessId(window, out var pid);
        _terminalWindow = window;
        _isTerminalWindow = ModeRouter.IsTerminalProcess(ProcessName(pid));
        return _isTerminalWindow;
    }

    private bool ForegroundIsTerminalOrCodeEditor()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return false;
        if (window == _macroWindow) return _macroSuppressed;
        GetWindowThreadProcessId(window, out var pid);
        _macroWindow = window;
        _macroSuppressed = ModeRouter.IsTerminalOrCodeEditorProcess(ProcessName(pid));
        return _macroSuppressed;
    }

    private bool ForegroundIsBrowserOrExcel()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return false;
        if (window == _suggestWindow) return _suggestWindowMatches;
        GetWindowThreadProcessId(window, out var pid);
        _suggestWindow = window;
        _suggestWindowMatches = ModeRouter.IsBrowserOrExcelProcess(ProcessName(pid));
        return _suggestWindowMatches;
    }

    private static List<ushort> HeldShiftKeys()
    {
        var shift = new List<ushort>(2);
        if (Down(0xA0)) shift.Add(0xA0);
        if (Down(0xA1)) shift.Add(0xA1);
        if (shift.Count == 0 && Down(VkShift)) shift.Add(VkShift);
        return shift;
    }

    private static void AddSuggestCancel(List<INPUT> inputs)
    {
        AddKey(inputs, VkSpace, 0, 0);
        AddKey(inputs, 0x08, 0, 0);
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
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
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

    private static void SendPasteWithBackspaces(int backspaces, string trailing, bool fixSuggest)
    {
        // A held Shift (typing capitals) would turn Backspace / Ctrl+V into Shift+Backspace / Ctrl+Shift+V.
        var shift = HeldShiftKeys();
        var ctrl = Down(VkControl);
        var inputs = new List<INPUT>((shift.Count + backspaces + 3 + trailing.Length) * 2);
        foreach (var vk in shift) inputs.Add(Key(vk, 0, KEYEVENTF_KEYUP));
        if (fixSuggest && !ctrl) AddSuggestCancel(inputs);   // Ctrl+Space would be a shortcut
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

    public void RestoreLastWindowFocus()
    {
        var target = LastExternalWindow;
        if (target == IntPtr.Zero || GetForegroundWindow() == target) return;
        if (IsIconic(target)) ShowWindow(target, 9);
        SetForegroundWindow(target);
    }

    /// <summary>Inserts text into the application the user was last working in.</summary>
    public async Task<bool> InsertIntoLastWindowAsync(string text)
    {
        try
        {
            ResetEngines();
            var target = LastExternalWindow;   // the timer may change it while we wait
            if (target == IntPtr.Zero) return false;
            if (GetForegroundWindow() != target)
            {
                if (IsIconic(target)) ShowWindow(target, 9);   // SW_RESTORE
                SetForegroundWindow(target);
                await Task.Delay(60);
                // Never type into a window other than the intended one.
                if (_disposed || GetForegroundWindow() != target) return false;
            }
            SendText(text);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return false;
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
                            return new IntPtr(1);
                        }
                        _swallowed.Remove(data.vkCode);
                    }
                    else if (message is WM_KEYUP or WM_SYSKEYUP && OnKeyUp(data))
                    {
                        return new IntPtr(1);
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

    /// <summary>Matches a "Alt+&lt;digit&gt;" hotkey string (e.g. "Alt+1") against a digit-row virtual-key code. "Off" never matches.</summary>
    private static bool MatchesDigitHotkey(string hotkey, uint vk) =>
        hotkey.Length == 5 && hotkey.StartsWith("Alt+", StringComparison.Ordinal) && vk == (uint)hotkey[4];

    private bool OnKeyUp(KBDLLHOOKSTRUCT data)
    {
        if (data.vkCode == _hotkeyHeldVk) _hotkeyHeldVk = 0;
        if (_chordArmed && (IsCtrlKey(data.vkCode) || IsShiftKey(data.vkCode)))
        {
            _chordArmed = false;
            _ctrlTapArmed = false;
            CycleModeByHotkey();
        }
        else if (_ctrlTapArmed && IsCtrlKey(data.vkCode) && !Down(VkShift) && !Down(VkMenu) && !Down(VkLWin) && !Down(VkRWin))
        {
            _ctrlTapArmed = false;
            if (Router.CurrentMode == InputMode.VI && !_isPasswordField && !SuspendComposition)
                Apply(Vietnamese.ToggleRawOrLock());
        }
        FlushPendingRetypeIfReady();
        return _swallowed.Remove(data.vkCode);
    }

    private void CycleModeByHotkey()
    {
        var wasEn = Router.CurrentMode == InputMode.EN;
        var retype = wasEn && Config.Vi.RetypeAfterSwitch && !_isPasswordField
            ? _retypeBuffer.Replay(Config.Vi, Config.Macros)
            : null;
        Router.Cycle();
        if (retype is not null && Router.CurrentMode == InputMode.VI)
        {
            _pendingRetype = retype;
            FlushPendingRetypeIfReady();
        }
    }

    private void FlushPendingRetypeIfReady()
    {
        if (_pendingRetype is not { } r) return;
        if (Down(VkControl) || Down(VkMenu) || Down(VkShift) || Down(VkLWin) || Down(VkRWin)) return;
        _pendingRetype = null;
        SendText(r.Replacement, r.BackspaceCount);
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
                CycleModeByHotkey();   // ignore auto-repeat
            }
            return true;
        }

        if (!win && !shift && Config.QuickToolsHotkey switch
            {
                "Ctrl+." => vk == 0xBE && ctrl && !alt,
                "Ctrl+Alt+E" => vk == 0x45 && ctrl && alt && !Down(0xA5),   // ignore AltGr+E
                "Alt+E" => vk == 0x45 && alt && !ctrl,
                _ => false,
            })
        {
            if (_hotkeyHeldVk != vk)   // ignore auto-repeat
            {
                _hotkeyHeldVk = vk;
                // Remember the target now; the polling timer may not have seen it yet.
                var foreground = GetForegroundWindow();
                GetWindowThreadProcessId(foreground, out var pid);
                if (foreground != IntPtr.Zero && pid != Compat.ProcessId) LastExternalWindow = foreground;
                _dispatcher.BeginInvoke(() =>
                {
                    if (_disposed) return;
                    ResetEngines();
                    QuickToolsRequested?.Invoke();
                });
            }
            return true;
        }

        if (!win && Config.SettingsHotkey switch
            {
                "Ctrl+Alt+S" => vk == 0x53 && ctrl && alt && !shift && !Down(0xA5),
                "Ctrl+Shift+F5" => vk == 0x74 && ctrl && shift && !alt,
                "Alt+S" => vk == 0x53 && alt && !ctrl && !shift,
                _ => false,
            })
        {
            if (_hotkeyHeldVk != vk)   // ignore auto-repeat
            {
                _hotkeyHeldVk = vk;
                _dispatcher.BeginInvoke(() =>
                {
                    if (_disposed) return;
                    ResetEngines();
                    SettingsRequested?.Invoke();
                });
            }
            return true;
        }

        if (IsCtrlKey(vk) && !shift && !alt && !win && !_chordArmed)
            _ctrlTapArmed = true;
        else if (!IsCtrlKey(vk))
            _ctrlTapArmed = false;

        if (!win && Config.ConvertSelectionHotkey switch
            {
                "Ctrl+Shift+F9" => vk == 0x78 && ctrl && shift && !alt,
                "Ctrl+Alt+C" => vk == 0x43 && ctrl && alt && !shift && !Down(0xA5),
                _ => false,
            })
        {
            if (_hotkeyHeldVk != vk)
            {
                _hotkeyHeldVk = vk;
                _dispatcher.BeginInvoke(() => _ = ConvertSelectionAsync());
            }
            return true;
        }

        if (alt && !shift && !win && (!ctrl || Down(0xA5)))   // ignore the phantom Ctrl that AltGr (right Alt) synthesizes
        {
            InputMode? jump = vk switch
            {
                _ when MatchesDigitHotkey(Config.JumpEnHotkey, vk) => InputMode.EN,
                _ when MatchesDigitHotkey(Config.JumpViHotkey, vk) => InputMode.VI,
                _ when MatchesDigitHotkey(Config.JumpZhHotkey, vk) => InputMode.ZH,
                _ => null,
            };
            if (jump is { } mode)
            {
                if (_hotkeyHeldVk != vk)
                {
                    _hotkeyHeldVk = vk;
                    Router.SetMode(mode);
                }
                return true;
            }
        }

        if (IsModifier(vk) || SuspendComposition) return false;
        _pendingRetype = null;

        var window = GetForegroundWindow();
        var clicked = (GetAsyncKeyState(0x01) & 1) != 0;
        if (window != _typingWindow)
        {
            _typingWindow = window;
            _swallowed.Clear();
            _hotkeyHeldVk = 0;
            _chordArmed = false;
            _isPasswordField = false;
            ResetEngines();
            RequestPasswordFieldCheck(window);
        }
        else if (clicked)
        {
            Vietnamese.Reset();   // the caret may have moved
            _retypeBuffer.Clear();
            RequestPasswordFieldCheck(window);
        }

        if (win)
        {
            ResetEngines();
            return false;
        }

        if (_isPasswordField)
        {
            _retypeBuffer.Clear();
            Vietnamese.Reset();
            return false;
        }

        if (Router.CurrentMode == InputMode.ZH && _preedit.Length > 0 && !ctrl && !alt && !shift && vk is VkUp or VkDown)
        {
            SetExpanded(vk == VkDown);
            return true;
        }

        var key = new KeyEvent((int)vk, ToChar(data, window, shift, ctrl, alt), shift, ctrl, alt);
        if (Config.Vi.VimMode && ForegroundIsTerminalProcess())
        {
            _vimTracker.OnKey((int)vk, key.Char, ctrl);
            if (_vimTracker.IsNormalOrCommandMode)
            {
                Vietnamese.Reset();
                return false;
            }
        }
        else if (_vimTracker.IsNormalOrCommandMode)
        {
            _vimTracker.Reset();
        }

        if (Router.CurrentMode == InputMode.EN)
        {
            if (ctrl || alt || vk is 0x0D or 0x09) _retypeBuffer.Clear();
            else if (vk == 0x08) _retypeBuffer.NoteBackspace();
            else if (key.Char is >= ' ' and <= '~') _retypeBuffer.NoteChar(key.Char);
            else if (key.Char == '\0') _retypeBuffer.Clear();
        }
        var allowMacro = !ForegroundIsTerminalOrCodeEditor();
        var result = Router.CurrentMode switch
        {
            InputMode.VI => Vietnamese.ProcessKey(key, allowMacro),
            InputMode.ZH => Chinese.ProcessKey(key),
            _ => allowMacro ? Vietnamese.ProcessMacroOnly(key) : EngineResult.PassThrough,
        };
        Apply(result);
        return result.Handled;
    }

    private async Task ConvertSelectionAsync()
    {
        try
        {
            if (_disposed || _isPasswordField) return;
            await Task.Delay(60);
            if (_disposed) return;

            // Release any lingering Shift/Ctrl/Alt before sending Ctrl+C.
            var release = new List<INPUT>(6);
            foreach (var vk in HeldShiftKeys()) release.Add(Key(vk, 0, KEYEVENTF_KEYUP));
            if (Down(VkControl)) release.Add(Key(VkControl, 0, KEYEVENTF_KEYUP));
            if (release.Count > 0) Send(release);

            var copy = new List<INPUT>(4)
            {
                Key(VkControl, 0, 0),
                Key(0x43, 0, 0),
                Key(0x43, 0, KEYEVENTF_KEYUP),
                Key(VkControl, 0, KEYEVENTF_KEYUP),
            };
            Send(copy);
            await Task.Delay(50);
            if (_disposed) return;

            var selected = ReadClipboardText();
            if (string.IsNullOrEmpty(selected)) return;
            var converted = TextConverter.ConvertLegacyToUnicode(selected);
            if (converted == selected) return;

            if (TrySetClipboardText(converted))
            {
                var paste = new List<INPUT>(4)
                {
                    Key(VkControl, 0, 0),
                    Key(0x56, 0, 0),
                    Key(0x56, 0, KEYEVENTF_KEYUP),
                    Key(VkControl, 0, KEYEVENTF_KEYUP),
                };
                Send(paste);
                ResetEngines();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    private string? ReadClipboardText()
    {
        if (_disposed || !_dispatcher.CheckAccess()) return null;
        _clipboardWindow ??= new HwndSource(new HwndSourceParameters("TriKeyClipboard") { ParentWindow = HWND_MESSAGE });
        var hwnd = _clipboardWindow.Handle;
        if (hwnd == IntPtr.Zero || !OpenClipboard(hwnd)) return null;
        try { return ReadClipboardTextUnlocked(); }
        finally { CloseClipboard(); }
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
        if (pid == Compat.ProcessId) return;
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

    /// <summary>UI Automation fallback for apps without a Win32 caret. Slow: never call from the hook.</summary>
    private static Point? GetAutomationCaretPoint()
    {
        try
        {
            var element = AutomationElement.FocusedElement;
            if (element is null || element.Current.ProcessId == Compat.ProcessId
                || !element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
                return null;
            var selection = ((TextPattern)pattern).GetSelection();
            if (selection is null || selection.Length == 0 || selection[0] is null) return null;
            var rects = selection[0].GetBoundingRectangles();
            var atStart = false;
            if (rects is null || rects.Length == 0)
            {
                // A collapsed caret has no rectangle; measure the character next to it.
                var range = selection[0].Clone();
                range.ExpandToEnclosingUnit(TextUnit.Character);
                rects = range.GetBoundingRectangles();
                atStart = true;
            }
            if (rects is null || rects.Length == 0) return null;
            var rect = atStart ? rects[0] : rects[^1];
            if (rect.IsEmpty || !Compat.IsFinite(rect.Left) || !Compat.IsFinite(rect.Right)
                || !Compat.IsFinite(rect.Bottom)
                || (rect.Left == 0 && rect.Top == 0 && rect.Right == 0 && rect.Bottom == 0))
                return null;
            return new Point(atStart ? rect.Left : rect.Right, rect.Bottom + 4);
        }
        catch (Exception ex)
        {
            // Providers in other processes can fail in many ways; fall back to the mouse position.
            Debug.WriteLine(ex);
            return null;
        }
    }

    /// <summary>Screen position (physical pixels) just below the caret; never blocks the UI/hook thread on UIA.</summary>
    public Point GetCaretScreenPoint()
    {
        var window = GetForegroundWindow();
        uint pid = 0;
        if (window != IntPtr.Zero)
        {
            var thread = GetWindowThreadProcessId(window, out pid);
            var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
            if (GetGUIThreadInfo(thread, ref info) && info.hwndCaret != IntPtr.Zero
                && (info.rcCaret.Left != 0 || info.rcCaret.Top != 0 || info.rcCaret.Right != 0 || info.rcCaret.Bottom != 0))
            {
                var point = new POINT { X = info.rcCaret.Left, Y = info.rcCaret.Bottom };
                if (ClientToScreen(info.hwndCaret, ref point)) return new Point(point.X, point.Y + 4);
            }
        }
        if (window != IntPtr.Zero && pid != Compat.ProcessId)
        {
            RequestAutomationCaretRefresh(window);
            if (_uiaWindow == window && _uiaCaret is { } cached) return cached;
        }
        GetCursorPos(out var cursor);
        if (window != IntPtr.Zero && GetWindowRect(window, out var r)
            && (cursor.X < r.Left || cursor.X > r.Right || cursor.Y < r.Top || cursor.Y > r.Bottom))
            return new Point(r.Left + 40, r.Bottom - 120);
        return new Point(cursor.X, cursor.Y + 20);
    }

    private void RequestPasswordFieldCheck(IntPtr window)
    {
        if (_disposed || window == IntPtr.Zero || Interlocked.CompareExchange(ref _passwordInFlight, 1, 0) != 0) return;
        _ = Task.Run(() =>
        {
            try
            {
                var isPwd = false;
                try
                {
                    var el = AutomationElement.FocusedElement;
                    if (el is not null && el.Current.ProcessId != Compat.ProcessId)
                        isPwd = el.Current.IsPassword;
                }
                catch { }
                if (_disposed) return;
                _passwordWindow = window;
                if (_typingWindow == window) _isPasswordField = isPwd;
            }
            finally
            {
                Volatile.Write(ref _passwordInFlight, 0);
            }
        });
    }

    private void RequestAutomationCaretRefresh(IntPtr window)
    {
        if (_disposed || Interlocked.CompareExchange(ref _uiaInFlight, 1, 0) != 0) return;
        var seq = Interlocked.Read(ref _uiaSeq);
        _ = Task.Run(() =>
        {
            try
            {
                var point = GetAutomationCaretPoint();
                if (_disposed || Interlocked.Read(ref _uiaSeq) != seq) return;
                _dispatcher.BeginInvoke(() =>
                {
                    if (_disposed || Interlocked.Read(ref _uiaSeq) != seq) return;
                    _uiaWindow = window;
                    _uiaCaret = point;
                    if (point is not null) CaretUpdated?.Invoke();
                });
            }
            finally
            {
                Volatile.Write(ref _uiaInFlight, 0);
            }
        });
    }
}
