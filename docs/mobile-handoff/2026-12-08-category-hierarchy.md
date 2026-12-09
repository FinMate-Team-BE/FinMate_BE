# Bàn giao mobile: danh mục cha–con (Phase 109, 2026-12-08)

Repo app: `Capstone_Project/FinMate_FE`, nhánh `dev/tuan`. Chi tiết API: `docs/categories-hierarchy-api.md`.

## 1. Cần sửa ngay, kể cả khi cờ còn tắt

`category_form_screen.dart` gửi `parentCategoryId` khi tạo hoặc sửa danh mục riêng. Backend nay trả **422 `CATEGORY_HIERARCHY_DISABLED`** khi cờ `features.categoryHierarchy` tắt (trước đây trả 200 — lỗi P2-5). Việc cần làm:

- Đọc cờ từ `GET /app-config` (`data.config.features.categoryHierarchy`). Cờ tắt thì **ẩn ô chọn nhóm cha**, không gửi `parentCategoryId`.
- Muốn bỏ cha của danh mục cũ: gửi `parentCategoryId = 00000000-0000-0000-0000-000000000000` (vẫn được khi cờ tắt).
- Thêm câu báo cho các mã lỗi 422 mới: `CATEGORY_PARENT_HAS_PARENT`, `CATEGORY_PARENT_PROTECTED`, `CATEGORY_PARENT_KIND_MISMATCH`.

## 2. Khi cờ bật

- **Chọn danh mục** (`category_picker_sheet.dart`, form giao dịch, ngân sách, khoản định kỳ, QR, purchase-check): hiển thị cây 1 cấp. `category.dart` đã có hàm dựng cây. Chọn được cả cha lẫn con.
- **Form danh mục riêng:** chỉ cho chọn cha là danh mục hệ thống không có cha, cùng loại, và không phải "Cho vay / Mượn". Tạo con không chọn loại thì lấy loại của cha.
- **Ngân sách** (`budgets_screen.dart`, `budget_form_screen.dart`): được đặt ngân sách cho con. Số đã chi của ngân sách cha **đã gồm** con, nên app không tự cộng.
- **Báo cáo** (`f2_category_report_screen.dart`, `analytics_screen.dart`): gửi `?groupByParent=true` để xem theo cha; cột ngân sách đã khớp.
- **Dự báo theo danh mục** (`forecast_screen.dart`): dòng là cha, con không có dòng riêng.
- **Lọc giao dịch theo cha** (`transactions_screen.dart`): kết quả đã gồm giao dịch ở các con.
- **Ẩn danh mục** (`categories_screen.dart`): ẩn cha thì các con cũng ẩn theo; hiện lại cha thì con vẫn ẩn, cần bật từng con.

## 3. Admin web

Admin và ops đặt cha cho danh mục hệ thống như Phase 108. Thêm: tắt cha thì các con cũng tắt. Bật lại cha không bật con.
