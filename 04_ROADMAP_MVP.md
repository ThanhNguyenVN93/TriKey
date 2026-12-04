# 04. Lộ Trình Phát Triển (Roadmap & MVP)

## Giai đoạn 1: Core Backend & TSF (MVP 1)
- [ ] Dựng khung **TSF (Text Services Framework)** trên Windows (tham khảo Weasel).
- [ ] Nhúng **OpenKey Engine (C++)** cho chế độ `VI`.
- [ ] Nhúng **`librime` + `rime-ice`** cho chế độ `ZH`.
- [ ] Xây dựng **Mode Router** chuyển đổi mượt mà `EN ➔ VI ➔ ZH` bằng phím tắt `Ctrl + Space`.
- [ ] Kiểm thử gõ ổn định trên Notepad, Chrome, Word, VS Code.

## Giai đoạn 2: UI Hiện Đại & Candidate Grid (MVP 2)
- [ ] Xây dựng **Floating Status Bar** (Dark Mode) báo hiệu trạng thái `EN / VI / ZH`.
- [ ] Xây dựng **Candidate Window** hỗ trợ 2 chế độ: 1 hàng ngang & lưới mở rộng `9x5`.
- [ ] Làm **Context Menu** chuột phải trên từ ứng viên (Ghim lên đầu / Xóa từ).
- [ ] Xây dựng **Settings Window (3 Tab)** với đầy đủ tùy chọn của OpenKey/EVKey và Rime.

## Giai đoạn 3: Tối Ưu & Công Cụ Mở Rộng (Release)
- [ ] Làm **Setup Wizard** hướng dẫn thiết lập nhanh lần đầu (có nút Preview).
- [ ] Tính năng **App-Aware Mode** (tự đổi ngôn ngữ theo từng ứng dụng).
- [ ] Tích hợp bảng **Emoji & Ký tự đặc biệt**.
- [ ] Đóng gói bộ cài đặt `.exe` / `.msi` (nhúng sẵn font *Noto Sans SC* để hiển thị đẹp trên mọi máy Windows 10/11).
