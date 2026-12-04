# TriKey (`frm_trikey`) — Bộ Gõ 3-in-1 (Việt – Trung – Anh)

**TriKey** là dự án bộ gõ đa ngôn ngữ thế hệ mới dành cho Windows 10/11, kết hợp:
- **Tiếng Việt:** Lõi **OpenKey** (C++, mã nguồn mở GPL-3.0) — Telex/VNI chuẩn xác, gõ tắt, kiểm tra chính tả, sửa lỗi trình duyệt/Excel.
- **Tiếng Trung:** Lõi **Rime (`librime`) + từ điển `rime-ice`** (C++, GPL-3.0) — 100% Offline, hỗ trợ gõ tắt phụ âm đầu, tự học thói quen.
- **Tiếng Anh:** Pass-through tốc độ cao, không độ trễ.
- **Giao diện (UI/UX):** Phong cách tối giản hiện đại (Dark Mode, WinUI 3 / Fluent Design) lấy cảm hứng từ **Sogou** và **EVKey**, hoàn toàn bằng Tiếng Việt / Tiếng Anh.

## Cấu trúc tài liệu thiết kế

| File | Nội dung |
| :--- | :--- |
| [01_ARCHITECTURE.md](./01_ARCHITECTURE.md) | Kiến trúc hệ thống, TSF, Mode Router, giao tiếp Backend ↔ UI |
| [02_UI_UX_DESIGN.md](./02_UI_UX_DESIGN.md) | Thiết kế giao diện: Setup Wizard, Floating Bar, Candidate Grid 9x5, Settings |
| [03_FEATURES_SPEC.md](./03_FEATURES_SPEC.md) | Đặc tả chi tiết tính năng cho VI, ZH, EN và công cụ mở rộng |
| [04_ROADMAP_MVP.md](./04_ROADMAP_MVP.md) | Lộ trình phát triển từ MVP đến bản phát hành chính thức |

## Tech Stack đề xuất
- **Core / Input Engine:** C++17 (Windows TSF + OpenKey Engine + `librime`)
- **UI Layer:** WinUI 3 (C# / C++) hoặc Tauri / WPF (tách tiến trình để không chặn luồng gõ phím)
- **Local Storage:** SQLite (lưu từ điển cá nhân, lịch sử ghim từ, cấu hình theo từng app)
- **License:** GPL-3.0 (tương thích hoàn toàn với OpenKey và Rime)
