# 01. Kiến Trúc Hệ Thống (System Architecture)

## 1. Nguyên tắc thiết kế cốt lõi
1. **Zero-Latency Typing:** Luồng bắt phím và xử lý ký tự phải chạy trong tiến trình native C++ với độ trễ `< 5ms`. Mọi tác vụ nặng (vẽ UI phức tạp, AI, lưu DB) phải chạy **bất đồng bộ (async)**.
2. **100% Offline & Privacy:** Không gửi dữ liệu gõ phím ra ngoài internet. Toàn bộ từ điển và lịch sử học thói quen lưu cục bộ.
3. **Tách biệt Backend & UI:** Backend lo TSF/Hook + Engine; UI chạy riêng và giao tiếp qua **Named Pipes / Shared Memory**.

---

## 2. Sơ đồ luồng xử lý (Flowchart)

```mermaid
flowchart TD
    A["Người dùng nhấn phím (Key Event)"] --> B["Windows TSF / Keyboard Hook"]
    B --> C{"Phím tắt chuyển Mode?\n(VD: Ctrl + Space)"}

    C -- "Có" --> D["Đổi Mode: EN ➔ VI ➔ ZH"]
    D --> E["Cập nhật Floating Bar UI"]

    C -- "Không" --> F{"Kiểm tra Mode hiện tại"}

    F -- "EN (Tiếng Anh)" --> G["Pass-through\n(Gửi thẳng phím tới App)"]

    F -- "VI (Tiếng Việt)" --> H["OpenKey Engine\n(Telex / VNI / Gõ tắt)"]
    H --> I["Xử lý bỏ dấu & ghép từ"]
    I --> J["Commit / Thay thế ký tự vào App"]

    F -- "ZH (Tiếng Trung)" --> K["Rime Engine (librime)\n(Tra từ điển rime-ice local)"]
    K --> L["Gửi danh sách Candidates tới UI"]
    L --> M["Hiển thị Candidate Window\n(1 hàng hoặc lưới 9x5)"]
    M --> N{"Người dùng chọn từ?\n(Số 1-9 / Space / Click)"}
    N -- "Chưa chọn" --> K
    N -- "Đã chọn" --> O["Commit chữ Hán vào App"]
```

---

## 3. Các thành phần chính

### A. Input Service Layer (Windows TSF)
- Sử dụng **Text Services Framework (TSF)** (tham khảo cấu trúc của **Weasel**) để:
  - Đăng ký làm bộ gõ chính thức trên Windows (không cần vào Language Settings tải gói ngôn ngữ).
  - Lấy chính xác tọa độ con trỏ chuột (caret position) trong Word, Chrome, VS Code, Electron... để vẽ **Candidate Window** bám sát chữ đang gõ.
- Dự phòng **Low-level Keyboard Hook (`WH_KEYBOARD_LL`)** cho một số game hoặc app đặc thù không hỗ trợ TSF đầy đủ.

### B. Mode Router & App-Aware Engine
- Theo dõi cửa sổ đang active (`GetForegroundWindow` + Process Name).
- Tự động chuyển Mode theo quy tắc người dùng đặt (ví dụ: `Code.exe` -> `EN`, `WINWORD.EXE` -> `VI`, `WeChat.exe` -> `ZH`).

### C. Language Engines
- **Vietnamese Engine (OpenKey):** Xử lý Telex, VNI, VIQR, kiểm tra chính tả, tự khôi phục phím với từ sai, gõ nhanh (`cc=ch`, `gg=gi`...).
- **Chinese Engine (`librime`):** Nạp schema `rime-ice` (Giản thể) và tùy chọn Phồn thể. Quản lý `userdb` để học từ hay dùng và xử lý ghim từ lên đầu.
