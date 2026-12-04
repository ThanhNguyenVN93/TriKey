# 03. Đặc Tả Tính Năng Chi Tiết (Features Specification)

## 1. Chế độ Tiếng Việt (`VI` — OpenKey Engine)
- **Kiểu gõ:** Telex, VNI, VIQR.
- **Bảng mã:** Unicode (mặc định), TCVN3 (ABC), VNI Windows.
- **Tính năng thông minh:**
  - Đặt dấu tự do & đặt dấu kiểu mới (`oà, uý`) hoặc cũ (`òa, úy`).
  - Kiểm tra chính tả & Tự động khôi phục phím khi gõ từ tiếng Anh xen kẽ.
  - Sửa lỗi gợi ý trên thanh địa chỉ trình duyệt (Chrome/Edge) và Excel.
  - Cho phép phụ âm `f, j, w, z` (hỗ trợ tên riêng, từ lóng).
  - Gõ nhanh: `cc=ch`, `gg=gi`, `kk=kh`, `nn=ng`, `qq=qu`, `pp=ph`, `tt=th`.
  - Bảng gõ tắt (Macro) hoạt động cả khi đang ở chế độ `EN` (tùy chọn).

---

## 2. Chế độ Tiếng Trung (`ZH` — Rime + `rime-ice`)
- **Bộ gõ Pinyin:** Hỗ trợ gõ đầy đủ và gõ tắt phụ âm đầu (ví dụ: `ds` -> `都是`, `但是`, `多少`).
- **Từ điển:** Tích hợp sẵn **`rime-ice` (雾凇拼音)** — cập nhật từ mới, từ mạng, thành ngữ.
- **Chuyển đổi Giản thể / Phồn thể:** Hỗ trợ chuyển nhanh `简体` ↔ `繁體`.
- **Dấu câu thông minh:** Gõ số thập phân (`1.5`) giữ nguyên dấu `.`, không biến thành `。`.
- **Quản lý từ vựng cá nhân:** Tự học từ hay gõ, hỗ trợ ghim từ lên vị trí số 1 và xóa từ gõ nhầm.

---

## 3. Chế độ Tiếng Anh (`EN`)
- Pass-through trực tiếp, độ trễ bằng 0.
- Tùy chọn giữ tính năng Gõ tắt (Macro) nếu người dùng muốn.

---

## 4. Công cụ mở rộng (Quick Tools — Việt hóa từ Sogou)
- **Kho Emoji & Ký tự đặc biệt:** Bảng chọn nhanh ký tự toán học, mũi tên, tiền tệ, emoji.
- **Vẽ tay chữ Hán (Handwriting) *(Giai đoạn sau)*:** Bảng vẽ chuột để nhận diện chữ Hán khi quên Pinyin.
- **Trợ lý AI mini *(Tùy chọn)*:** Dịch nhanh Việt – Trung – Anh hoặc viết lại câu (người dùng tự nhập API Key).
