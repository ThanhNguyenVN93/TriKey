#include "core/ModeRouter.h"

namespace trikey {

ModeRouter::ModeRouter() : currentMode_(InputMode::VI) {}

InputMode ModeRouter::cycleMode() {
    switch (currentMode_) {
        case InputMode::EN: currentMode_ = InputMode::VI; break;
        case InputMode::VI: currentMode_ = InputMode::ZH; break;
        case InputMode::ZH: currentMode_ = InputMode::EN; break;
    }
    return currentMode_;
}

void ModeRouter::setMode(InputMode mode) {
    currentMode_ = mode;
}

InputMode ModeRouter::getMode() const {
    return currentMode_;
}

void ModeRouter::setAppRule(const std::string& processName, InputMode mode) {
    appRules_[processName] = mode;
}

void ModeRouter::onForegroundAppChanged(const std::string& processName) {
    auto it = appRules_.find(processName);
    if (it != appRules_.end()) {
        currentMode_ = it->second;
    }
}

std::string ModeRouter::getModeName() const {
    switch (currentMode_) {
        case InputMode::EN: return "EN";
        case InputMode::VI: return "VI";
        case InputMode::ZH: return "ZH";
    }
    return "EN";
}

} // namespace trikey
