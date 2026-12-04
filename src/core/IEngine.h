#pragma once
#include <string>
#include <vector>

namespace trikey {

struct KeyEvent {
    int vkCode = 0;      // Virtual-Key code
    char ch = 0;         // ASCII character (if printable)
    bool isShift = false;
    bool isCtrl = false;
    bool isAlt = false;
};

struct CandidateItem {
    std::string text;
    std::string comment; // Optional Pinyin/meaning hint
    bool isPinned = false;
};

struct EngineResult {
    bool handled = false;              // true = chặn phím gốc, false = cho đi qua app
    std::string commitText;            // Chuỗi cần chèn vào app
    int backspaceCount = 0;            // Số ký tự cần xóa trước khi chèn (dùng cho Telex/VNI)
    std::string preedit;               // Chuỗi đang gõ dở (VD: "ds")
    std::vector<CandidateItem> candidates; // Danh sách gợi ý (cho tiếng Trung)
};

class IEngine {
public:
    virtual ~IEngine() = default;
    virtual EngineResult processKey(const KeyEvent& key) = 0;
    virtual void reset() = 0;
};

} // namespace trikey
