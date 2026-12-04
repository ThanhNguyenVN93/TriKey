#pragma once
#include <string>
#include <unordered_map>

namespace trikey {

enum class InputMode {
    EN, // Tiếng Anh (Pass-through)
    VI, // Tiếng Việt (OpenKey Engine)
    ZH  // Tiếng Trung (Rime Engine)
};

class ModeRouter {
public:
    ModeRouter();

    // Xoay vòng chế độ: EN -> VI -> ZH -> EN
    InputMode cycleMode();

    // Đặt chế độ trực tiếp
    void setMode(InputMode mode);
    InputMode getMode() const;

    // Quy tắc tự động đổi Mode theo tên tiến trình (VD: "Code.exe" -> EN)
    void setAppRule(const std::string& processName, InputMode mode);
    void onForegroundAppChanged(const std::string& processName);

    std::string getModeName() const;

private:
    InputMode currentMode_;
    std::unordered_map<std::string, InputMode> appRules_;
};

} // namespace trikey
