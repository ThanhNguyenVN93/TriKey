#include <iostream>
#include "core/ModeRouter.h"
#include "core/VietnameseEngine.h"
#include "core/ChineseEngine.h"
#include "tsf/WinKeyHook.h"

int main() {
    trikey::ModeRouter router;
    trikey::VietnameseEngine viEngine;
    trikey::ChineseEngine zhEngine;

    router.setAppRule("Code.exe", trikey::InputMode::EN);
    router.setAppRule("WINWORD.EXE", trikey::InputMode::VI);
    router.setAppRule("WeChat.exe", trikey::InputMode::ZH);

    std::cout << "TriKey Core Engine initialized.\n";
    std::cout << "Active Mode: " << router.getModeName() << "\n";

    // Mô phỏng gõ "ds" ở chế độ ZH
    router.setMode(trikey::InputMode::ZH);
    zhEngine.processKey({0, 'd', false, false, false});
    auto res = zhEngine.processKey({0, 's', false, false, false});

    std::cout << "ZH Preedit: " << res.preedit << " -> Candidates: " << res.candidates.size() << "\n";
    for (size_t i = 0; i < res.candidates.size(); ++i) {
        std::cout << "  " << (i + 1) << ". " << res.candidates[i].text << "\n";
    }

    return 0;
}
