#pragma once
#include "core/IEngine.h"
#include <string>
#include <unordered_map>

namespace trikey {

enum class ViInputMethod { Telex, VNI, VIQR };
enum class ViCharset { Unicode, TCVN3, VNIWindows };

struct ViSettings {
    ViInputMethod method = ViInputMethod::Telex;
    ViCharset charset = ViCharset::Unicode;
    bool freeTone = true;          // Đặt dấu tự do
    bool modernTone = false;       // oà, uý thay vì òa, úy
    bool spellCheck = true;        // Kiểm tra chính tả
    bool autoRestore = true;       // Tự khôi phục phím với từ sai
    bool allowFJWZ = false;        // Cho phép f, j, w, z làm phụ âm
    bool quickTelex = false;       // cc=ch, gg=gi, kk=kh...
    bool macroEnabled = true;      // Gõ tắt
};

// Adapter chuẩn bị nhúng OpenKey C++ Engine
class VietnameseEngine : public IEngine {
public:
    VietnameseEngine();
    EngineResult processKey(const KeyEvent& key) override;
    void reset() override;

    void updateSettings(const ViSettings& settings);
    const ViSettings& getSettings() const;
    void addMacro(const std::string& shortcut, const std::string& expansion);

private:
    ViSettings settings_;
    std::string buffer_;
    std::unordered_map<std::string, std::string> macros_;
};

} // namespace trikey
