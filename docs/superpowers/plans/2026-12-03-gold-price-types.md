# Đọc giá vàng theo từng loại và nơi bán — kế hoạch triển khai

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Mỗi bước dùng `- [ ]`.

**Goal:** Đọc đúng giá của TỪNG loại vàng tại TỪNG nơi bán trên mỗi trang nguồn, xác nhận khi hai nguồn khớp, và để trợ lý tính theo loại vàng người dùng hỏi.

**Architecture:** Giữ bộ đọc bảng giá theo luật (`GoldTableParser`) và luật xác nhận hai nguồn (`FuelPriceConfirmer`). Sửa ba chỗ: tên dòng phải đứng ĐẦU dòng chữ của trang (không bắt "SJC" trong "BTMC SJC"), mỗi loại vàng có tên riêng cho từng tên miền, và đọc được giá viết thập phân theo "triệu đồng/lượng". Công cụ trợ lý nhận thêm loại vàng. Danh sách loại vàng nằm ở cấu hình admin, không trong code.

**Tech Stack:** ASP.NET Core 9, FastAPI. Không thêm thư viện.

**Nối tiếp:** `2026-12-01-gold-price-assistant.md` (Task 1–6 đã xong, chưa commit).

## Vì sao phải sửa (kiểm ngày 2026-12-03)

Bộ đọc hiện lấy dòng ĐẦU TIÊN trên trang có chữ "SJC" kèm số hợp lệ. Trên cả hai trang, giá khác nhau theo nơi bán và loại vàng, nên hai nguồn có thể đọc hai dòng khác nhau và không bao giờ khớp (11:15 hôm nay: 24h 132/136 triệu, CafeF 131/135,5 triệu).

Xăng không có vấn đề này: bộ đọc giá xăng đã đọc đủ 6 loại và báo lỗi nếu thiếu loại bắt buộc. Plan này không đụng giá xăng.

### Trang 24h (`gia-vang-hom-nay-c425.html`), bảng HTML tĩnh, đơn vị "nghìn đồng/lượng"
Mỗi dòng một nơi bán: `SJC`, `DOJI HN`, `DOJI SG`, `BTMH`, `BTMC VRTL`, `BTMC SJC`, `Phú Qúy SJC`, `PNJ TP.HCM`, `PNJ Hà Nội`. Trang không ghi rõ mỗi dòng là vàng miếng hay vàng nhẫn.

### Trang CafeF (`trong-nuoc.chn`), chữ hiển thị
- Ô tóm tắt: "Giá vàng miếng SJC — Mua vào 132,000 — Bán ra 136,000" và "Giá vàng nhẫn — Mua vào 129,500 — Bán ra 134,500", đơn vị "nghìn đồng/ lượng".
- Bảng Bảo Tín Mạnh Hải: "Nhẫn ép vỉ Kim Gia Bảo 129.50 / 134.50", "Vàng miếng SJC 132.00 / 136.00", vàng nữ trang…, đơn vị "triệu đồng/ lượng" (số thập phân, bộ đọc hiện KHÔNG đọc được).
- Giá PNJ (20 loại) và các tab khác chỉ có trong dữ liệu JSON nhúng của trang, không hiện thành chữ. **Không dùng** (định dạng nội bộ, không công bố; đơn vị lẫn lộn giữa các dòng).

### Loại vàng hai nguồn cùng có (giá 11:35 ngày 03/12 khớp nhau)
| Mã đề xuất | Tên hiển thị | Tên trên 24h | Tên trên CafeF | Mua / bán |
|---|---|---|---|---|
| `sjc_bar` | vàng miếng SJC | `SJC` | `Giá vàng miếng SJC`, `Vàng miếng SJC` | 132.000.000 / 136.000.000 |
| `btmh_ring` | vàng nhẫn Bảo Tín Mạnh Hải | `BTMH` | `Nhẫn ép vỉ Kim Gia Bảo` | 129.500.000 / 134.500.000 |

DOJI, BTMC, Phú Quý, PNJ chỉ có trên 24h dưới dạng đọc được: một nguồn thì không được xác nhận (luật dự án), nên chưa có trong bản này.

**Chưa chắc:** dòng `BTMH` của 24h có đúng là "nhẫn ép vỉ Kim Gia Bảo" không (chỉ khớp giá trong một lần xem), và ô "Giá vàng miếng SJC" của CafeF là giá của SJC hay của Bảo Tín Mạnh Hải (trang ghi "Nguồn: Bảo Tín Mạnh Hải"). Task 3 kiểm nhiều ngày trước khi bật cho người dùng.

## Global Constraints

- Tiền `long` đồng; số thập phân trên trang chỉ được quy đổi bằng phép tính nguyên.
- Tên dòng, tên theo trang, đơn vị: cấu hình `marketData.gold` (admin sửa được), không trong code.
- Chỉ đọc chữ hiển thị qua `SafeWebFetcher` + `HtmlTextExtractor`; không gọi API ngầm, không đọc JSON nội bộ của trang, tôn trọng `robots.txt`.
- Cấu hình đã lưu của admin phải còn chạy sau khi deploy (trường mới có mặc định).
- TDD; chỉ chạy test phần đã sửa; chạy full backend một lần ở cuối, hỏi trước.
- Không commit/push khi chưa được bảo. Build lại 8080 và đổi DB chung: hỏi trước.

## Review Focus

1. "SJC" nằm giữa dòng ("BTMC SJC", "Phú Qúy SJC") không được đọc thành giá vàng miếng SJC. (Task 1)
2. Cùng một tên xuất hiện hai lần trên trang với hai cặp giá khác nhau: không chọn bừa, bỏ loại đó ở lượt này. (Task 1)
3. "129.50" theo "triệu đồng/lượng" = 129.500.000; "129,500" theo "nghìn đồng/lượng" vẫn là 129.500.000; số thập phân dưới đơn vị nghìn bị bỏ. (Task 1)
4. Cấu hình cũ chỉ có `names` (chưa có tên theo trang) vẫn đọc, nhưng theo luật đầu dòng. (Task 2)
5. Trợ lý không nhận loại vàng lạ do AI bịa; không nói loại thì dùng vàng miếng SJC và ghi rõ. (Task 4)

---

### Task 1: Bộ đọc giá vàng theo dòng và theo trang

**Files:** Modify `Application/MarketData/GoldTableParser.cs`, `MarketDataService.cs` (hai chỗ gọi `Parse` truyền tên miền nguồn), `Admin/SystemConfig/SystemConfigDocument.cs` (`GoldRow`, `GoldUnit`). Test: `Tests/Unit/Application/MarketData/GoldTableParserTests.cs`.

**Interfaces — Produces:**
- `GoldTableParser.Parse(string pageText, GoldSettings settings, string? domain = null)`.
- `GoldRow.SourceNames : IReadOnlyList<GoldSourceNames>` với `record GoldSourceNames { string Domain; IReadOnlyList<string> Names; }`: có tên miền khớp thì CHỈ dùng tên đó, không thì dùng `Names` chung.
- `GoldUnit.DecimalPlaces : int` (mặc định 0): số chữ số thập phân được phép với đơn vị này; thêm đơn vị mặc định `{ "triệu đồng/lượng", 1_000_000, DecimalPlaces = 2 }`.

Luật mới (cơ chế chung, không theo trang cụ thể):
- Tên dòng phải đứng **đầu một dòng chữ** của trang (`HtmlTextExtractor` đã xuống dòng ở `tr`, `div`, `p`…), so không phân biệt hoa thường, khoảng trắng gộp.
- Số thập phân chỉ nhận khi đơn vị của dòng cho phép; quy đổi bằng số nguyên.
- Một tên khớp nhiều chỗ: tất cả cặp giá hợp lệ phải bằng nhau, khác nhau thì không đọc loại đó (kèm cảnh báo cho màn thử nguồn).

- [x] Test (fixture tự dựng theo cấu trúc thật, không chép trang): bảng kiểu 24h có `SJC`, `BTMC SJC`, `Phú Qúy SJC` → `sjc_bar` lấy đúng dòng `SJC`.
- [x] Test: khối kiểu CafeF "Giá vàng miếng SJC / Mua vào 132,000 / Bán ra 136,000 / Đơn vị: nghìn đồng/ lượng" → 132.000.000 / 136.000.000.
- [x] Test: bảng "Nhẫn ép vỉ Kim Gia Bảo / 129.50 / 1.20 / 134.50 / 1.20 … Đơn vị: triệu đồng/ lượng" → 129.500.000 / 134.500.000 (cột tăng giảm ngoài khoảng giá bị bỏ).
- [x] Test: "129.50" dưới "nghìn đồng/lượng" → không đọc.
- [x] Test: hai chỗ cùng tên, giá khác → không đọc; giá giống → đọc.
- [x] Test: `SourceNames` của `cafef.vn` không áp cho trang `24h.com.vn`; không truyền tên miền → dùng `Names`.
- [x] Sửa, chạy `GoldTableParserTests`, `MarketDataTests`, `PriceReaffirmTests`.

**Đã làm 2026-12-03:** 321/321 test thị trường qua (chưa chạy full). Trên trang thật tải 11:35 hôm nay, cả 24h và CafeF đọc ra `sjc_bar` 132.000.000/136.000.000 và `btmh_ring` 129.500.000/134.500.000. Khác plan: (1) chưa có cảnh báo trên màn thử nguồn khi một tên ra hai giá khác nhau, chỉ bỏ loại đó; (2) thêm 'Giá vàng miếng SJC' vào `names` mặc định của `sjc_bar`, vì với luật đầu dòng ô tóm tắt CafeF bắt đầu bằng tên đó.

### Task 2: Cấu hình hai loại vàng mặc định và kiểm hợp lệ

**Files:** Modify `SystemConfigDocument.cs` (mặc định `Rows`), `SystemConfigDocumentValidator.cs`, `docs/market-data-api.md`. Test: validator và `GoldQuoteTests.cs`.

Mặc định:
- `sjc_bar` / "vàng miếng SJC": `Names` giữ `["Vàng miếng SJC", "SJC"]`; `SourceNames`: `24h.com.vn → ["SJC"]`, `cafef.vn → ["Giá vàng miếng SJC", "Vàng miếng SJC"]`.
- `btmh_ring` / "vàng nhẫn Bảo Tín Mạnh Hải": `Names` `["Nhẫn ép vỉ Kim Gia Bảo"]`; `SourceNames`: `24h.com.vn → ["BTMH"]`, `cafef.vn → ["Nhẫn ép vỉ Kim Gia Bảo"]`; `Enabled = false` cho tới khi Task 3 xác nhận.

**Interfaces — Produces:** `GoldRow.Enabled : bool` (mặc định true). Dòng tắt vẫn đọc khi thử nguồn nhưng không xác nhận, không đưa cho trợ lý.

- [x] Test validator: tối đa 10 tên miền mỗi loại, tên miền viết thường, mỗi tên ≤ 50 ký tự; `DecimalPlaces` 0–3.
- [x] Test: cấu hình đã lưu không có `sourceNames`/`enabled`/`decimalPlaces` vẫn hợp lệ và đọc như cũ (luật đầu dòng).
- [x] **Lưu ý triển khai:** cấu hình admin đã lưu đè danh sách `rows` mặc định, nên hai dòng mới chỉ có hiệu lực sau khi admin lưu lại cấu hình `marketData.gold`. Ghi rõ trong tài liệu và Task 5.

**Đã làm 2026-12-03:** `GoldRow.Enabled`, mặc định hai loại, kiểm hợp lệ `sourceNames` và `decimalPlaces`; bước xác nhận và `GoldQuoteService` bỏ qua loại tắt. 346/346 test thị trường, cấu hình, báo giá, công cụ vàng qua (chưa chạy full). Sửa có chủ ý một test cũ: trang CafeF 23/11 nay đọc ra thêm vàng nhẫn nên test chỉ kiểm phần vàng miếng.

### Task 3: Kiểm trên trang thật nhiều ngày (không cần code mới)

- [ ] Chạy bộ đọc mới (chương trình thử như ngày 01/12, trên bản tải về) với 24h và CafeF, **3 lần trong 3 ngày khác nhau**, ghi giá từng loại từng nguồn.
- [ ] `sjc_bar`: hai nguồn khớp bao nhiêu lần? Lệch thì ghi giờ cập nhật của từng trang.
- [ ] `btmh_ring`: dòng `BTMH` của 24h có luôn bằng "Nhẫn ép vỉ Kim Gia Bảo" của CafeF không? Không luôn bằng thì giữ tắt và ghi lại.
- [ ] Ghi kết quả vào `test-reports/`, chủ dự án quyết định bật `btmh_ring`.

### Task 4: Trợ lý tính theo loại vàng

**Files:** Modify `Application/Agent/Tools/SimulateGoldPurchaseTool.cs` (thêm `IRuntimeDescribedTool`), `MarketData/GoldQuoteService.cs` (bỏ qua dòng `Enabled = false`), `ai-service/app/agent/planner.py` (lời nhắc), `docs/agent-api.md`. Test: `SimulateGoldPurchaseToolTests.cs`, `GoldQuoteTests.cs`, `test_agent_planner.py`.

**Interfaces — Produces:** tham số `gold_type` (string, tùy chọn) của `simulate_gold_purchase`; mô tả công cụ lúc lập kế hoạch liệt kê các loại đang có giá còn hạn dạng `mã = tên hiển thị`.

- [x] Test: `gold_type` vắng → `sjc_bar`; bằng chứng `gold_quote` ghi đúng tên hiển thị của loại đã dùng.
- [x] Test: `gold_type` không có trong cấu hình hoặc đang tắt → `Rejected("invalid_argument:gold_type")` (AI không bịa được loại).
- [x] Test: loại hợp lệ nhưng giá quá hạn → `gold_price_stale` như hiện tại.
- [x] Test planner: lời nhắc nói chọn `gold_type` theo loại người dùng nói (nhẫn, miếng), không nói thì để trống.
- [x] Chạy test trợ lý và planner.

**Đã làm 2026-12-03:** 359/359 test backend (trợ lý, báo giá, cấu hình) và 354/354 test ai-service liên quan qua; chưa thử AI thật. Khác plan: mô tả công cụ liệt kê mọi loại ĐANG BẬT (không lọc theo giá còn hạn); loại bật nhưng hết hạn giá thì công cụ trả `gold_price_stale`. Sửa thêm: khi planner đổi công cụ vàng sang mua thường thì bỏ cả `gold_type`, không thì backend từ chối.

**Full test 2026-12-03 (trước Task 5):** backend 5357/5358 (1 h 7 m, 2 luồng); đỏ duy nhất là `MethodSelectionOnSeedDataTests…GetsCashFlowBudget…`, lỗi đã biết chờ quyết định sản phẩm (CLAUDE.md), không liên quan giá vàng. ai-service unit 2470 passed, 1 skipped.

### Task 5: Triển khai và kiểm thật (hỏi trước)

- [x] Gắn nhãn image cũ, sao lưu DB, build lại backend và ai-service.
- [x] Admin lưu lại cấu hình `marketData.gold` (nếu đã có bản lưu) để có `sourceNames` mới; bấm "Kiểm tra nguồn" cả hai trang, kiểm `goldPrices` đọc đúng dòng.
- [ ] Chờ một lượt job: `gold_prices` có `sjc_bar` với `source_domains` đủ hai tên miền.
- [x] Thử AI thật: "mua 2 chỉ vàng", "mua 2 chỉ vàng nhẫn", "mua 1 cây vàng miếng SJC" → đúng loại, đúng giá, có giờ cập nhật.
- [x] Ghi kết quả vào báo cáo.

**Đã làm 2026-12-03:** xem `test-reports/2026-12-02-gold-assistant/bao-cao.md` (mục 03/12). Cấu hình lưu thành phiên bản 3 qua API admin vì trang admin không thêm được mục có cấu trúc. Còn: chờ lượt job kế tiếp (16:05) xác nhận lại bằng bộ đọc mới.

### Task 6: Không lặng lẽ đổi loại vàng (thêm 2026-12-03 sau khi chốt phạm vi)

Chốt với chủ dự án: chỉ hỗ trợ vàng miếng SJC; không mở rộng PNJ/nhiều loại/xăng trong đồ án (ghi là hướng phát triển). Lỗi phải sửa: hỏi "2 chỉ vàng PNJ" thì trợ lý từng tính theo giá vàng miếng SJC mà không nói.

- [x] `gold_type = other` khi người dùng nói loại không có trong danh sách (mô tả công cụ và lời nhắc planner nói rõ, bỏ câu "không có mã khớp thì bỏ trống").
- [x] Hỏi theo số chỉ với `other` → `gold_kind_unavailable`: "Mình chưa có giá của loại vàng bạn hỏi…, cho mình số tiền định chi hoặc hỏi theo vàng miếng SJC". Hỏi theo số tiền vẫn đánh giá, không kèm `gold_quote`.
- [x] Test: 362/362 backend liên quan, 226/226 ai-service liên quan.
- [x] Build lại ai-service và backend trên 8080 (hỏi trước), thử Gemini thật: "mua 2 chỉ vàng PNJ", "mua 2 chỉ vàng nhẫn", "mua 2 chỉ vàng", "mua vàng PNJ 20 triệu".
- [x] Thử thật phát hiện "vàng ta" bị tính như SJC và "vàng 18K 5 chỉ" bị hỏi lại: thêm `gold_other_kinds` + mở rộng `gold_kind_words` (dữ liệu), planner tự đánh dấu `other` khi AI để trống. Kết quả trong báo cáo 03/12 (chiều).
- [ ] Giới hạn chấp nhận: "mua 1 cây vàng miếng SJC có ổn không" vẫn bị từ chối (AI đọc "có ổn không" là hỏi ý kiến). Khi bật thêm loại vàng nhẫn, `gold_other_kinds` có chữ "nhẫn": AI để trống loại thì sẽ thành `other`; cần xem lại danh sách lúc đó.

## Chưa làm trong plan này

Giá PNJ, DOJI, BTMC, Phú Quý (cần nguồn thứ hai đọc được dạng chữ, hoặc xin API chính thức), vàng nữ trang và vàng theo tuổi (18K, 24K), giá theo khu vực, dữ liệu JSON nhúng của CafeF, đổi lịch job.
