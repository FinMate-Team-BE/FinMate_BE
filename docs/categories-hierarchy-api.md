# Danh mục cha–con (Phase 109)

Sau cờ `features.categoryHierarchy` (mặc định **tắt**). Cờ tắt thì mọi số liệu như trước, và **không đặt được danh mục cha** ở bất kỳ API nào (admin, ops, người dùng). Quy tắc R1–R9 đã duyệt ngày 2026-12-07.

## Quy tắc

| Mã | Quy tắc |
|---|---|
| R1 | Một cấp: con không có con; danh mục đang có con không làm con được. |
| R2 | Con cùng loại (`expense` / `income`) với cha. Tạo con không gửi `kind` thì lấy loại của cha. |
| R3 | Được đặt ngân sách cho con, kể cả khi cha cũng có ngân sách. Chi ở con tính vào **cả** ngân sách con lẫn ngân sách cha; ngân sách tổng và mọi tổng chung chỉ đếm **một lần**. |
| R4 | Đổi cha (gán, bỏ, chuyển) thì kỳ **đang chạy** của ngân sách cha cũ và cha mới (cá nhân lẫn nhóm) được tính lại bằng một job nền. Kỳ đã đóng giữ nguyên. Cảnh báo theo `BudgetAlertJob` (mỗi giờ). |
| R5 | Danh mục riêng chỉ làm con của danh mục **hệ thống** đang dùng, cùng loại. |
| R6 | Tắt (admin/ops) hoặc ẩn (người dùng) danh mục cha thì các con theo. Bật hoặc hiện lại cha **không** tự bật các con. |
| R7 | Danh mục được bảo vệ (`income`, `loan`, `other`) không làm con. "Cho vay / Mượn" (`loan`) không có con. |
| R8 | Mọi số **theo một danh mục** gồm danh mục đó và các con: ngân sách và cảnh báo T1/T2, dự báo vượt ngân sách, dự báo theo danh mục, phát hiện bất thường (so với mẫu của cả nhóm cha), purchase-check, hũ, kế hoạch tài chính, trợ lý AI, thống kê qua chat, lọc giao dịch, CSV. Khớp khoản định kỳ, ghi đè theo cửa hàng/đối tác, bộ nhớ hoá đơn và ai-service giữ theo đúng danh mục được chọn. |
| R9 | Danh mục nhóm (`GroupCategory`) vẫn phẳng. Ngân sách nhóm theo danh mục hệ thống áp R8. |

## Thay đổi API

### `POST /api/v1/categories`, `PATCH /api/v1/categories/{id}` (người dùng)

`parentCategoryId` (đã có) nay theo cờ và các quy tắc trên. Lỗi mới, đều 422:

| Mã | Khi nào |
|---|---|
| `CATEGORY_HIERARCHY_DISABLED` | Cờ tắt mà gửi `parentCategoryId` khác `Guid.Empty`. Gửi `Guid.Empty` (bỏ cha) vẫn được. **Trước Phase 109 lời gọi này trả 200 (lỗi P2-5).** |
| `CATEGORY_PARENT_INVALID` | (đã có) Cha không phải danh mục hệ thống đang dùng. |
| `CATEGORY_PARENT_HAS_PARENT` | Cha đã là con (R1). |
| `CATEGORY_PARENT_PROTECTED` | Cha là "Cho vay / Mượn" (R7). |
| `CATEGORY_PARENT_KIND_MISMATCH` | Loại khác loại của cha, khi tạo hoặc khi đổi `kind` / cha (R2). |

### `GET /api/v1/transactions?categoryId=`, `GET /api/v1/exports/transactions.csv?categoryId=`

Khi cờ bật, lọc theo danh mục cha trả cả giao dịch ở các con.

### `GET /api/v1/reports/...?groupByParent=true`

Như Phase 108: cờ bật thì gộp con vào cha. Cột ngân sách nay khớp với cột chi đã gộp, vì kỳ ngân sách cha đã gồm con.

### `GET /api/v1/forecast/categories`

Khi cờ bật, mỗi dòng là một danh mục **cha** (hoặc danh mục không có cha), đã gồm chi của các con; con không có dòng riêng, nên tổng các dòng không đổi. Giới hạn: con có ngân sách riêng không có dòng dự báo riêng.

### Admin / ops

Như Phase 108 (`ADMIN_CATEGORY_HIERARCHY_DISABLED`, `ADMIN_SYSTEM_CATEGORY_HIERARCHY_INVALID`). Thêm: tắt danh mục cha thì các con cũng bị tắt (R6); đổi cha thì xếp hàng job tính lại (R4).

## DB

Migration `CategoryHierarchyGuard`: trigger `trg_categories_hierarchy_guard` chặn R1, R2, R7 khi `parent_category_id` hoặc `kind` đổi (SQLSTATE 23514, ràng buộc `chk_categories_hierarchy`). Dòng cũ không bị kiểm khi sửa cột khác. Khi chạy, migration chỉ báo **số** dòng đang vi phạm (NOTICE). Ứng dụng luôn kiểm trước và trả 422; lỗi 23514 chỉ là chốt chặn và hiện chưa đổi thành 422.

## Điều kiện bật cờ

1. Merge PR backend này, chạy migration.
2. Bàn giao app (`docs/mobile-handoff/2026-12-08-category-hierarchy.md`).
3. Bật `features.categoryHierarchy` rồi **khởi động lại backend**, để seeder gieo 25 danh mục con.
