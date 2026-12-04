cmake_minimum_required(VERSION 3.20)
project(TriKey VERSION 0.1.0 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_executable(TriKey
    src/main.cpp
    src/core/ModeRouter.cpp
    src/core/VietnameseEngine.cpp
    src/core/ChineseEngine.cpp
    src/core/ConfigManager.cpp
    src/tsf/WinKeyHook.cpp
)

target_include_directories(TriKey PRIVATE src)

if(WIN32)
    target_link_libraries(TriKey PRIVATE user32 psapi)
endif()
