# 04. Lộ Trình Phát Triển (Roadmap & MVP)

## Giai đoạn 1: Core Backend & Input Hook (MVP 1)
- [x] Xây dựng lớp bắt phím **Win32 Low-Level Keyboard Hook (`WH_KEYBOARD_LL`) + `SendInput` (`KEYEVENTF_UNICODE`)** chống đệ quy qua `InjectedTag` (`0x54524B59`).
- [x] Hoàn thiện **VietnameseEngine** (chuẩn OpenKey: Telex / VNI / VIQR, Unicode / TCVN3 / VNI Windows, bỏ dấu tự do, kiểu dấu mới/cũ, kiểm tra chính tả, tự khôi phục từ sai, `f j w z`, gõ nhanh, Macro).
- [x] Hoàn thiện **ChineseEngine** (tương thích `librime` + `rime-ice`, nhúng từ điển lõi + nạp `.dict.yaml` ngoài, gõ tắt phụ âm đầu, ghép câu DP, Giản/Phồn thể, dấu câu thông minh, `userdb.json`).
- [x] Xây dựng **ModeRouter** chuyển đổi mượt mà `EN ➔ VI ➔ ZH` bằng phím tắt (`Ctrl + Space` / `Ctrl + Shift` / `Alt + Z`).
- [x] Bộ kiểm thử tự động `TriKey.Tests` (82 test cases đạt 100%).

## Giai đoạn 2: UI Hiện Đại & Candidate Grid (MVP 2)
- [x] Xây dựng **Floating Status Bar** (`WS_EX_NOACTIVATE`, Dark/Light Mode, kéo thả, lưu vị trí, chế độ Tối giản/Đầy đủ) báo hiệu trạng thái `EN / VI / ZH` và dấu câu `，。` / `,.`.
- [x] Xây dựng **Candidate Window** (`WS_EX_NOACTIVATE`, bám tọa độ con trỏ qua `GetGUIThreadInfo`) hỗ trợ 2 chế độ: 1 hàng ngang & lưới mở rộng `9x5` (45 từ).
- [x] Làm **Context Menu** chuột phải trên từ ứng viên (`📌 Ghim lên đầu` / `🗑️ Xóa từ này`).
- [x] Xây dựng **Settings Window (3 Tab)** với đầy đủ tùy chọn Chung, Tiếng Việt và Tiếng Trung.

## Giai đoạn 3: Tối Ưu & Công Cụ Mở Rộng (Release)
- [x] Làm **Setup Wizard** hướng dẫn thiết lập nhanh lần đầu (3 bước + nút `Preview` gõ thử trực tiếp).
- [x] Tính năng **App-Aware Mode** (theo dõi tiến trình foreground và tự đổi ngôn ngữ theo từng ứng dụng).
- [x] Tích hợp bảng **Quick Tools** (Emoji, Ký tự đặc biệt, chèn trực tiếp vào app trước đó + trợ lý dịch AI tùy chọn BYO-Key).
- [x] Hệ thống **System Tray**, **Auto-Update** bảo mật (`SHA-256` + chống Zip-Slip/SSRF) và script đóng gói `scripts/package.ps1` (`.zip` + `SHA256SUMS.txt`).
