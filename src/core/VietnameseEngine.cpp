#include "core/VietnameseEngine.h"

namespace trikey {

VietnameseEngine::VietnameseEngine() {
    // Một số từ gõ tắt mẫu
    macros_["tphcm"] = "Thành phố Hồ Chí Minh";
    macros_["vn"] = "Việt Nam";
}

EngineResult VietnameseEngine::processKey(const KeyEvent& key) {
    EngineResult res;
    if (key.ch >= 'a' && key.ch <= 'z') {
        buffer_ += key.ch;
        // TODO: Gọi OpenKey Engine (vconvert/Telex) tại đây
        res.handled = false; // Tạm thời pass-through trong bản khung
    } else if (key.vkCode == 0x20 || key.vkCode == 0x0D) { // Space / Enter
        if (settings_.macroEnabled && macros_.count(buffer_)) {
            res.handled = true;
            res.backspaceCount = static_cast<int>(buffer_.size());
            res.commitText = macros_[buffer_] + (key.vkCode == 0x20 ? " " : "");
        }
        buffer_.clear();
    }
    return res;
}

void VietnameseEngine::reset() {
    buffer_.clear();
}

void VietnameseEngine::updateSettings(const ViSettings& settings) {
    settings_ = settings;
}

const ViSettings& VietnameseEngine::getSettings() const {
    return settings_;
}

void VietnameseEngine::addMacro(const std::string& shortcut, const std::string& expansion) {
    macros_[shortcut] = expansion;
}

} // namespace trikey
