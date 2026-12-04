#pragma once
#include <string>
#include "core/ModeRouter.h"
#include "core/VietnameseEngine.h"
#include "core/ChineseEngine.h"

namespace trikey {

struct AppConfig {
    InputMode defaultMode = InputMode::VI;
    std::string switchHotkey = "Ctrl+Space";
    bool startWithWindows = true;
    bool appAwareMode = true;
    bool darkMode = true;
    ViSettings vi;
    ZhSettings zh;
};

class ConfigManager {
public:
    explicit ConfigManager(const std::string& configPath = "trikey_config.ini");

    bool load(AppConfig& outConfig);
    bool save(const AppConfig& config);

private:
    std::string configPath_;
};

} // namespace trikey
