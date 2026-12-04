# 02. Thiết Kế Giao Diện & Trải Nghiệm (UI/UX Design)

## 1. Bảng màu chuẩn (Dark Mode)
- **App Background:** `#121316`
- **Surface / Card:** `#1E2025`
- **Elevated / Popup:** `#252830`
- **Border:** `#333742`
- **Primary Accent (Cam Sogou):** `#FF5722`
- **Secondary Accent (Xanh dương):** `#4DABF7`
- **Text Primary:** `#F1F3F5`
- **Text Secondary:** `#9AA0A6`

---

## 2. Các màn hình & thành phần UI

### A. Setup Wizard (Hướng dẫn cài đặt lần đầu)
- Thiết kế dạng thanh/card tối giản bo góc (giống `设置向导` của Sogou), có nút **Preview**.
- Cho phép người mới chọn nhanh trong 3 bước:
  1. Kiểu gõ tiếng Việt (`Telex` / `VNI`).
  2. Phím tắt xoay vòng `EN / VI / ZH` (mặc định `Ctrl + Space`).
  3. Giao diện thanh nổi (Tối giản / Đầy đủ).

### B. Thanh trạng thái nổi (Floating Status Bar)
- Dạng viên thuốc (pill) nhỏ gọn, có thể kéo thả và ghim ở góc màn hình.
- Hiển thị rõ:
  - Nút chuyển nhanh: `EN` | `VI` | `ZH` (active tô màu cam `#FF5722`).
  - Nút dấu câu (`，。` vs `,.`) khi ở chế độ `ZH`.
  - Nút mở **Quick Tools** (Emoji, Ký tự đặc biệt, Vẽ tay).
  - Nút mở **Cài đặt (Settings)**.

### C. Candidate Window (Bảng gợi ý chữ Hán)
- **Chế độ thu gọn (mặc định):** 1 hàng ngang gồm 5–9 từ ứng viên, từ số 1 tô màu nổi bật.
- **Chế độ mở rộng (như Sogou):** Bấm nút mũi tên `▼` (hoặc phím tắt) để bung thành **lưới 9 cột x 5 hàng (45 từ)**.
- **Context Menu (Chuột phải vào từng từ):**
  - `📌 Ghim lên đầu` (tăng trọng số từ trong `userdb`).
  - `🗑️ Xóa từ này` (xóa khỏi từ điển cá nhân).

### D. Cửa sổ Cài đặt Full (Settings Window)
Chia làm **3 Tab** bên trái (kết hợp bố cục EVKey + OpenKey):
1. **Chung (General):** Phím tắt chuyển Mode, khởi động cùng Windows, Theme (Dark/Light), quy tắc tự đổi Mode theo từng ứng dụng.
2. **Tiếng Việt (OpenKey):** Bảng mã (`Unicode`, `TCVN3`, `VNI Windows`), Kiểu gõ (`Telex`, `VNI`), các nút gạt Switch cho: Bỏ dấu tự do, Kiểm tra chính tả, Tự khôi phục từ sai, Cho phép `f j w z`, Gõ nhanh, Bảng gõ tắt (Macro).
3. **Tiếng Trung (Rime):** Số lượng từ gợi ý (5–9), Giản thể/Phồn thể, Dấu câu thông minh, Quản lý từ điển cá nhân.
