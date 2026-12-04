#include "core/ChineseEngine.h"

namespace trikey {

ChineseEngine::ChineseEngine() = default;

EngineResult ChineseEngine::processKey(const KeyEvent& key) {
    EngineResult res;
    if (key.ch >= 'a' && key.ch <= 'z') {
        pinyinBuffer_ += key.ch;
        res.handled = true;
        res.preedit = pinyinBuffer_;

        // TODO: Gọi librime (RimeProcessKey + RimeGetContext) tại đây
        if (pinyinBuffer_ == "ds") {
            res.candidates = {
                {"都是", "", false}, {"但是", "", false}, {"多少", "", false},
                {"当时", "", false}, {"打算", "", false}, {"到时", "", false},
                {"倒是", "", false}, {"电视", "", false}, {"第三", "", false}
            };
        }
    } else if (key.vkCode == 0x20 && !pinyinBuffer_.empty()) { // Space chọn từ đầu tiên
        res.handled = true;
        res.commitText = (pinyinBuffer_ == "ds") ? "都是" : pinyinBuffer_;
        pinyinBuffer_.clear();
    } else if (key.vkCode == 0x1B && !pinyinBuffer_.empty()) { // Esc hủy
        res.handled = true;
        pinyinBuffer_.clear();
    }
    return res;
}

void ChineseEngine::reset() {
    pinyinBuffer_.clear();
}

void ChineseEngine::updateSettings(const ZhSettings& settings) {
    settings_ = settings;
}

bool ChineseEngine::pinCandidate(const std::string& /*word*/) {
    // TODO: Tăng weight trong Rime userdb
    return true;
}

bool ChineseEngine::deleteCandidate(const std::string& /*word*/) {
    // TODO: Gọi RimeDeleteCandidateOnCurrentPage
    return true;
}

} // namespace trikey
