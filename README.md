# TriKey (`frm_trikey`) — Bộ Gõ 3-in-1 (Việt – Trung – Anh)

**TriKey** là bộ gõ đa ngôn ngữ dành cho Windows 10/11 (`.NET 10` WPF + Win32 Low-Level Keyboard Hook & `SendInput`), kết hợp:
- **Tiếng Việt (`VI`):** Lõi gõ chuẩn **OpenKey** — Telex / VNI / VIQR, Unicode / TCVN3 / VNI Windows, bỏ dấu tự do, kiểu dấu mới/cũ (`oà, uý` vs `òa, úy`), kiểm tra chính tả, tự khôi phục từ sai, cho phép `f j w z`, gõ nhanh (`cc=ch, gg=gi...`), gõ tắt (Macro) cả ở chế độ EN.
- **Tiếng Trung (`ZH`):** Lõi Pinyin tương thích **Rime + `rime-ice`** — 100% Offline, nhúng sẵn từ điển lõi + nạp trực tiếp các file `.dict.yaml` từ `rime-ice`, gõ tắt phụ âm đầu (`ds` → 45+ từ cho lưới 9×5), ghép câu nhiều âm tiết, Giản thể ↔ Phồn thể, dấu câu thông minh (`1.5` giữ `.`), tự học thói quen & ghim/xóa từ trong `userdb.json`.
- **Tiếng Anh (`EN`):** Pass-through trực tiếp, độ trễ `< 5ms`, tùy chọn giữ Macro.
- **Giao diện (UI/UX):** Dark Mode / Light Mode phong cách **Sogou + EVKey** (Setup Wizard 3 bước + Preview, Floating Status Bar không cướp focus, Candidate Window 1 hàng / lưới 9×5 + Context Menu ghim/xóa, Settings 3 Tab, Quick Tools Emoji & Ký tự đặc biệt + AI dịch tùy chọn BYO-Key, System Tray).

## Cấu trúc dự án

| Đường dẫn | Nội dung |
| :--- | :--- |
| [TriKey.sln](./TriKey.sln) | Solution `.NET 10` (`TriKey.Core`, `TriKey.App`, `TriKey.Tests`) |
| [src/TriKey.Core](./src/TriKey.Core) | Lõi `VietnameseEngine`, `ChineseEngine`, `ModeRouter`, `ConfigManager`, `Localization`, `QuickToolsData`, `UpdateService` |
| [src/TriKey.App](./src/TriKey.App) | Ứng dụng WPF + Win32 Hook (`WH_KEYBOARD_LL`, `SendInput`), Floating Bar, Candidate 9×5, Wizard, Settings, Quick Tools, Tray |
| [tests/TriKey.Tests](./tests/TriKey.Tests) | Bộ kiểm thử tự động `SelfTest` (86 test cases) |
| [scripts/setup_deps.ps1](./scripts/setup_deps.ps1) | Tải bộ từ điển `iDvel/rime-ice` (`.dict.yaml`) vào `data/rime-ice` & `%LocalAppData%\TriKey\rime-ice` |
| [scripts/package.ps1](./scripts/package.ps1) | Đóng gói `TriKey-v{ver}-win-x64.zip` + `SHA256SUMS.txt` |

## Build, Test & Chạy

```powershell
# Build toàn bộ solution
dotnet build TriKey.sln -m:1 --disable-build-servers

# Chạy bộ kiểm thử tự động (86 test cases)
dotnet run --project tests/TriKey.Tests/TriKey.Tests.csproj

# Chạy ứng dụng TriKey
dotnet run --project src/TriKey.App/TriKey.App.csproj

# (Tùy chọn) Tải đầy đủ từ điển rime-ice
powershell -ExecutionPolicy Bypass -File scripts/setup_deps.ps1

# Đóng gói bản phát hành Windows x64
powershell -ExecutionPolicy Bypass -File scripts/package.ps1 -Version 1.0.0 -SelfContained
```

## Tài liệu thiết kế
- [01_ARCHITECTURE.md](./01_ARCHITECTURE.md)
- [02_UI_UX_DESIGN.md](./02_UI_UX_DESIGN.md)
- [03_FEATURES_SPEC.md](./03_FEATURES_SPEC.md)
- [04_ROADMAP_MVP.md](./04_ROADMAP_MVP.md)
