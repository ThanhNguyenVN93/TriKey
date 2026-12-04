#pragma once
#include <functional>
#include <string>
#include "core/IEngine.h"

namespace trikey {

class WinKeyHook {
public:
    using KeyCallback = std::function<bool(const KeyEvent&)>; // true = chặn phím

    WinKeyHook();
    ~WinKeyHook();

    bool install(KeyCallback callback);
    void uninstall();

    // Lấy tên tiến trình đang active (VD: "Code.exe") để App-Aware Mode xử lý
    static std::string getForegroundProcessName();
};

} // namespace trikey
