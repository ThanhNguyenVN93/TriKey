#include "core/ConfigManager.h"
#include <fstream>
#include <sstream>

namespace trikey {

ConfigManager::ConfigManager(const std::string& configPath) : configPath_(configPath) {}

bool ConfigManager::load(AppConfig& outConfig) {
    std::ifstream in(configPath_);
    if (!in.is_open()) return false;

    std::string line;
    while (std::getline(in, line)) {
        auto pos = line.find('=');
        if (pos == std::string::npos) continue;
        std::string key = line.substr(0, pos);
        std::string val = line.substr(pos + 1);

        if (key == "switchHotkey") outConfig.switchHotkey = val;
        else if (key == "startWithWindows") outConfig.startWithWindows = (val == "1");
        else if (key == "appAwareMode") outConfig.appAwareMode = (val == "1");
        else if (key == "darkMode") outConfig.darkMode = (val == "1");
        else if (key == "vi.freeTone") outConfig.vi.freeTone = (val == "1");
        else if (key == "vi.spellCheck") outConfig.vi.spellCheck = (val == "1");
        else if (key == "zh.simplified") outConfig.zh.simplified = (val == "1");
    }
    return true;
}

bool ConfigManager::save(const AppConfig& config) {
    std::ofstream out(configPath_);
    if (!out.is_open()) return false;

    out << "switchHotkey=" << config.switchHotkey << "\n"
        << "startWithWindows=" << (config.startWithWindows ? "1" : "0") << "\n"
        << "appAwareMode=" << (config.appAwareMode ? "1" : "0") << "\n"
        << "darkMode=" << (config.darkMode ? "1" : "0") << "\n"
        << "vi.freeTone=" << (config.vi.freeTone ? "1" : "0") << "\n"
        << "vi.spellCheck=" << (config.vi.spellCheck ? "1" : "0") << "\n"
        << "zh.simplified=" << (config.zh.simplified ? "1" : "0") << "\n";
    return true;
}

} // namespace trikey
