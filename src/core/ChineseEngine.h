#pragma once
#include "core/IEngine.h"
#include <string>
#include <vector>

namespace trikey {

struct ZhSettings {
    bool simplified = true;        // Giản thể (true) / Phồn thể (false)
    bool smartPunctuation = true;  // Dấu câu thông minh (1.5 không thành 1。5)
    int pageSize = 9;              // 9 từ / hàng (mở rộng 9x5 = 45 từ)
};

// Adapter chuẩn bị nhúng librime + từ điển rime-ice
class ChineseEngine : public IEngine {
public:
    ChineseEngine();
    EngineResult processKey(const KeyEvent& key) override;
    void reset() override;

    void updateSettings(const ZhSettings& settings);
    bool pinCandidate(const std::string& word);
    bool deleteCandidate(const std::string& word);

private:
    ZhSettings settings_;
    std::string pinyinBuffer_;
};

} // namespace trikey
