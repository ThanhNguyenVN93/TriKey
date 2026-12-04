#include "tsf/WinKeyHook.h"

#ifdef _WIN32
#include <windows.h>
#include <psapi.h>
#endif

namespace trikey {

#ifdef _WIN32
static HHOOK g_hook = nullptr;
static WinKeyHook::KeyCallback g_callback;

static LRESULT CALLBACK LowLevelKeyboardProc(int nCode, WPARAM wParam, LPARAM lParam) {
    if (nCode == HC_ACTION && (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN)) {
        auto* kbd = reinterpret_cast<KBDLLHOOKSTRUCT*>(lParam);
        KeyEvent ev;
        ev.vkCode = static_cast<int>(kbd->vkCode);
        ev.isShift = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
        ev.isCtrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
        ev.isAlt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;

        if (ev.vkCode >= 'A' && ev.vkCode <= 'Z') {
            ev.ch = static_cast<char>(ev.vkCode - 'A' + 'a');
        }

        if (g_callback && g_callback(ev)) {
            return 1; // Chặn phím gốc
        }
    }
    return CallNextHookEx(g_hook, nCode, wParam, lParam);
}
#endif

WinKeyHook::WinKeyHook() = default;
WinKeyHook::~WinKeyHook() { uninstall(); }

bool WinKeyHook::install(KeyCallback callback) {
#ifdef _WIN32
    g_callback = std::move(callback);
    g_hook = SetWindowsHookExW(WH_KEYBOARD_LL, LowLevelKeyboardProc, GetModuleHandleW(nullptr), 0);
    return g_hook != nullptr;
#else
    (void)callback;
    return false;
#endif
}

void WinKeyHook::uninstall() {
#ifdef _WIN32
    if (g_hook) {
        UnhookWindowsHookEx(g_hook);
        g_hook = nullptr;
    }
#endif
}

std::string WinKeyHook::getForegroundProcessName() {
#ifdef _WIN32
    HWND hwnd = GetForegroundWindow();
    if (!hwnd) return "";
    DWORD pid = 0;
    GetWindowThreadProcessId(hwnd, &pid);
    HANDLE hProc = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, FALSE, pid);
    if (!hProc) return "";
    char buf[MAX_PATH] = {0};
    if (GetModuleBaseNameA(hProc, nullptr, buf, MAX_PATH)) {
        CloseHandle(hProc);
        return std::string(buf);
    }
    CloseHandle(hProc);
#endif
    return "";
}

} // namespace trikey
