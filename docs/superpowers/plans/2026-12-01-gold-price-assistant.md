# Trợ lý đánh giá khả năng mua vàng — kế hoạch triển khai

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (hoặc subagent-driven-development nếu chủ dự án chọn). Mỗi bước dùng `- [ ]`.

**Goal:** Hỏi "mua 2 chỉ vàng được không?" thì trợ lý lấy giá vàng đã xác nhận, đánh giá khả năng chi trả dựa trên toàn bộ dữ liệu tài chính, và không khuyên nên hay không nên mua.

**Architecture:** Dùng lại phần thu thập giá vàng có sẵn (`MarketDataRefreshJob`, `GoldTableParser`, `FuelPriceConfirmer`, bảng `gold_prices`) và công cụ `simulate_purchase`. Thêm: giờ xác nhận gần nhất, một công cụ `simulate_gold_purchase`, bộ đọc số lượng vàng tất định, và sửa định tuyến. Backend tính mọi con số, AI không đoán giá.

**Tech Stack:** ASP.NET Core 9, EF Core/PostgreSQL, FastAPI. Không thêm thư viện.

## Quyết định đã chốt (spec)

- Chỉ đánh giá khả năng chi trả. Không khuyên mua/bán, không dự đoán giá, không đưa tin tức vào câu trả lời.
- Giá dùng để tính: **giá bán ra** (người dùng mua).
- Cập nhật ít nhất mỗi ngày: **giữ nguyên job 3 giờ**, không đổi lịch.
- Giá dùng được khi được xác nhận trong **36 giờ** (`marketData.gold.maxQuoteAgeHours`, admin sửa được; 36 là đề xuất). Quá hạn: không quy đổi số chỉ, hỏi người dùng định chi bao nhiêu.
- Bản đầu chỉ **vàng miếng SJC** (`sjc_bar`). Vàng nhẫn, nữ trang: chưa làm; câu trả lời phải ghi rõ đang tính theo vàng miếng SJC.
- Câu cố định: "Mình chỉ tính ảnh hưởng đến tiền của bạn, không khuyên nên hay không nên mua vàng. Giá tại cửa hàng có thể khác."

## Nguồn giá (kiểm ngày 2026-12-01)

Cách kiểm: đọc `robots.txt`, tải một lần bằng User-Agent chung, rồi chạy **đúng** `HtmlTextExtractor` + `GoldTableParser` của dự án trên bản tải về.

| Nguồn | Hạng trong `trustedDomains` | Đọc được | Ghi chú |
|---|---|---|---|
| `https://www.24h.com.vn/gia-vang-hom-nay-c425.html` | licensed (180/GP-STTTT) | ✅ mua 130.800.000 / bán 135.300.000 | Trang ghi nguồn giavang.net, pnj.com.vn, baotinmanhhai.vn |
| `https://cafef.vn/du-lieu/gia-vang-hom-nay/trong-nuoc.chn` | licensed (2216/GP-TTĐT) | ✅ cùng cặp giá | Chủ quản khác 24h |
| sjc.com.vn | official | ❌ | HTML tĩnh không có bảng giá (nạp bằng JavaScript) |
| pnj.com.vn/site/gia-vang, giavang.pnj.com.vn | official | ❌ | Như trên |
| giavang.doji.vn (→ banggia.doji.vn) | official | ❌ | Như trên |
| btmc.vn | official | ❌ | Như trên |
| tuoitre.vn/gia-vang-e592.htm | licensed | ❌ | Trang tin, không có bảng đúng dạng |
| giavang.org, webgia.com | không có tên | Không dùng | Dự án quy định không dùng |

Số giấy phép lấy từ cấu hình mặc định của dự án (kiểm 2026-11-23), hôm nay không kiểm lại.

Kết luận: dùng **24h + CafeF** (đủ `minAgreeingSources = 2`).

Rủi ro đã biết:
- Chỉ có 2 nguồn: một trang hỏng hoặc cập nhật lệch giờ là lượt đó không xác nhận được. Giảm nhẹ: job chạy 8 lượt/ngày, hạn 36 giờ, admin nhập tay khi giá đã đổi. **Lưu ý:** admin nhập lại đúng giá đang lưu bị từ chối (`GOLD_PRICE_UNCHANGED`), nên chưa có cách làm mới tay một giá đứng yên khi nguồn hỏng; chờ chủ dự án quyết.
- Hai báo có thể cùng lấy số từ một nơi, nên "2 nguồn khớp" không chứng minh giá đúng. 24h dẫn cả giavang.net (trang tổng hợp).
- Chưa đọc điều khoản sử dụng của hai trang; `robots.txt` không thay thế điều khoản. **Phải kiểm trước khi phát hành thật.**
- Chưa tải thử bằng User-Agent thật của backend (`FinMateBot/1.0`); `robots.txt` cho phép cả tên đó.
- Không gọi endpoint ngầm của SJC/PNJ/DOJI. Muốn dùng nguồn chính thức: xin phép hoặc hỏi API chính thức từ doanh nghiệp.

## Global Constraints

- Tiền là `long`/`BIGINT` đồng; không `decimal`/`double`. Thời gian là `DateTimeOffset`.
- Từ khóa và mẫu câu nằm ở `intent_cues.json` / DB, không viết trong code.
- Chỉ mở kết nối ra ngoài qua `SafeWebFetcher`; trang từ chối thì dừng.
- TDD. Chỉ chạy test của phần đã sửa; chạy rộng phải hỏi trước (riêng khi có migration, hỏi chạy full).
- **Không commit/push khi chủ dự án chưa bảo.** Thư mục đang có nhiều thay đổi chưa commit; nên commit chúng trước khi bắt đầu.
- Build lại server dùng chung và mọi thay đổi DB dùng chung: hỏi trước.

## Review Focus

1. Giá quá hạn hoặc chưa có: không được quy đổi, không được dùng số AI tự đoán. (Task 2, 3)
2. "Chỉ" nghĩa là "only" ("chỉ còn 2 triệu mua vàng được không") không được đọc thành số chỉ. (Task 4)
3. Ghi chi "mua 2 chỉ vàng 27 triệu" vẫn là ghi giao dịch. (Task 5)
4. "Vàng có tăng không", "mua vàng có lời không", kể cả gõ không dấu: phải từ chối. (Task 5, 6)
5. "Váng sữa", "vang đỏ", "áo màu vàng" không bị coi là mua vàng. (Task 4, 5)

---

### Task 0: Bật nguồn giá (không cần code)

- [ ] Chủ dự án (đăng nhập admin web) thêm 2 link ở trên vào Market sources.
- [ ] Bấm "test" từng nguồn: mong đợi `goldPrices` có `sjc_bar`.
- [ ] Chờ một lượt job (hoặc chạy tay trên Hangfire nếu đang bật), kiểm `SELECT * FROM gold_prices;` có 1 dòng, `source_domains` đủ 2 tên miền.
- [ ] Nếu backend thật không đọc được: dừng, báo chủ dự án.

### Task 1: Lưu giờ xác nhận gần nhất

Hiện `FuelPriceConfirmer` gặp giá không đổi thì `continue`, không ghi lại gì, nên không biết giá còn mới hay không.

**Files:** Modify `Domain/Entities/MarketData.cs`, `Infrastructure/Persistence/Configurations/MarketDataConfigurations.cs`, `Application/MarketData/FuelReadingValidator.cs`, `Application/MarketData/MarketDataService.cs`, `Application/Common/Interfaces/IMarketDataRepository.cs`, `Infrastructure/Persistence/Repositories/MarketDataRepository.cs`, `docs/market-data-api.md`; migration `AddGoldPriceConfirmedAt`. Test: `Tests/Unit/Application/MarketData/PriceReaffirmTests.cs`, `Tests/Integration/Controllers/MarketDataTests.cs`.

**Interfaces — Produces:** `GoldPrice.ConfirmedAt : DateTimeOffset` (cột `confirmed_at NOT NULL`, backfill = `first_seen_at`); `FuelConfirmation.Reaffirmed : IReadOnlyList<string>` (mã giá mà đủ nguồn báo đúng giá đang lưu); `Task MarkGoldPriceConfirmedAsync(Guid id, DateTimeOffset at, CancellationToken ct)`; `GoldPriceDto.ConfirmedAt`.

- [x] Test fail trước: 2 nguồn khác chủ báo đúng giá đang lưu → `Reaffirmed` chứa `sjc_bar`, `Confirmed` rỗng; chỉ 1 nguồn → cả hai rỗng; giá admin sửa tay mà nguồn còn báo giá cũ (`heldStale`) → không reaffirm.
- [x] Integration fail trước: sau lượt đọc thứ hai cùng giá, vẫn 1 dòng nhưng `confirmed_at` mới hơn `first_seen_at`.
- [x] Sửa: thêm vào `Reaffirmed` ở nhánh `SamePrice`; `ConfirmGoldAsync` cập nhật dòng mới nhất. Giá mới hoặc nhập tay: `ConfirmedAt = FirstSeenAt`.
- [x] Migration; chạy test hai file trên và `GoalMarketTests`, `MarketAlertsTests`.

**Đã làm 2026-12-01:** 215/215 test liên quan thị trường qua (chưa chạy full). Migration `20261201163737_AddGoldPriceConfirmedAt`, chưa áp lên DB dùng chung. Lệnh lấp dữ liệu cũ mới chạy trên bảng rỗng.

### Task 2: Đọc báo giá còn hạn

**Files:** Create `Application/MarketData/GoldQuoteService.cs`; Modify `Admin/SystemConfig/SystemConfigDocument.cs`, `SystemConfigDocumentValidator.cs`, `API/Program.cs`. Test: `Tests/Unit/Application/MarketData/GoldQuoteTests.cs`.

**Interfaces — Produces:**
`GoldSettings.MaxQuoteAgeHours = 36` (hợp lệ 1–168);
`record GoldQuote(string GoldKey, string Label, long SellCentsPerTael, DateTimeOffset ConfirmedAt, IReadOnlyList<string> SourceDomains, bool Manual)`;
`IGoldQuoteService.GetAsync(string goldKey, DateTimeOffset now, CancellationToken ct) : Task<GoldQuote?>`;
`static long GoldQuoteMath.Cost(long sellCentsPerTael, long goldPhan)` = làm tròn LÊN của `sell × phân / 100` (1 lượng = 10 chỉ = 100 phân).

- [x] Test: tuổi 35 giờ → có giá; 37 giờ → null; không có dòng → null; `gold.Enabled=false` → null; `Cost(135_300_000, 20) == 27_060_000`; `Cost(135_300_001, 1) == 1_353_001`.
- [x] Cài đặt, đăng ký DI, chạy test.

**Đã làm 2026-12-01:** `GoldQuoteService.cs`; 359/359 test báo giá, cấu hình và thị trường qua (chưa chạy full).

### Task 3: Công cụ `simulate_gold_purchase`

**Files:** Create `Application/Agent/Tools/SimulateGoldPurchaseTool.cs`; Modify `AgentOrchestrator.cs` (`RememberedArgs`, câu thiếu dữ liệu, ghép câu cố định giống cảnh báo độ phủ), `API/Program.cs`, `docs/agent-api.md`. Test: `Tests/Unit/Application/Agent/SimulateGoldPurchaseToolTests.cs`, bổ sung `AgentOrchestratorTests.cs`.

**Interfaces — Consumes:** `IGoldQuoteService`, `GoldQuoteMath.Cost`, `SimulatePurchaseTool.RunAsync`.
**Produces:** tool `simulate_gold_purchase` với `gold_phan` (int, tùy chọn, 1–100000), `price_vnd` (int, tùy chọn), `purchase_in_days` (int, tùy chọn). Đúng một trong `gold_phan`/`price_vnd`. Bằng chứng mới `gold_quote` (đồng/lượng, nguồn `Document`, `SourceName` = tên miền, `AsOf` = `ConfirmedAt`, chữ ghi "vàng miếng SJC, giá bán ra") và `gold_note` (câu cố định).

- [x] Test: `gold_phan=20`, giá bán 135.300.000 → bằng chứng `price` = 27.060.000, nguồn `Estimated`, chữ không ghi "do người dùng nêu"; có `gold_quote`, `gold_note`.
- [x] Test: không có giá còn hạn + `gold_phan` → `InsufficientData("gold_price_stale")`; câu: "Mình chưa có giá vàng mới nên chưa tính theo số chỉ. Bạn cho mình biết số tiền định chi nhé."
- [x] Test: `price_vnd` khi không có giá → vẫn đánh giá, không có `gold_quote`.
- [x] Test: thiếu cả hai hoặc đủ cả hai → `Rejected("invalid_argument:gold_phan")`.
- [x] Test: tóm tắt cho vàng không dùng chữ "phù hợp" (dễ hiểu là tán thành); AI bỏ qua `gold_note` thì câu trả lời vẫn có câu cố định ở cuối.
- [x] Cài đặt (gói `SimulatePurchaseTool`, không chép logic dòng tiền), chạy test.

**Đã làm 2026-12-02:** 504/504 test trợ lý, cấu hình và mô phỏng mua qua (chưa chạy full). Câu chữ về vàng nằm ở `AgentTexts` để admin sửa được. **Không build lại backend trước khi xong Task 4:** bộ lập kế hoạch sẽ thấy công cụ mới nhưng chưa kiểm được số chỉ do AI điền.

### Task 4: AI service — đọc số lượng vàng và lập kế hoạch

**Files:** Create `ai-service/app/services/gold_quantity.py`; Modify `app/data/intent_cues.json` (+ `PATTERN_GROUPS` trong `intent_cues.py`), `app/agent/planner.py`. Test: `tests/unit/test_gold_quantity.py`, `test_agent_planner.py`.

**Interfaces — Produces:** `find_gold_phan(text: str) -> int | None`. Mẫu và hệ số đơn vị (`chỉ`=10, `cây`/`lượng`=100, `phân`=1) nằm ở `intent_cues.json`.

- [x] Test: "mua 2 chỉ vàng" → 20; "nửa chỉ vàng" → 5; "2 chỉ rưỡi vàng" → 25; "1 cây vàng" → 100; "mua 2 chi vang" → 20.
- [x] Test trả None: "chỉ còn 2 triệu mua vàng được không", "2 chị em đi mua váng sữa", "mua 1 cây quất", "mua vàng 20 triệu"; câu có hai số lượng khác nhau.
- [x] Test planner: `gold_phan` AI điền sai được thay bằng số đọc từ câu; câu không có số lượng thì bỏ bước và hỏi "Bạn định mua mấy chỉ vàng, hoặc chi bao nhiêu tiền?".
- [x] Sửa lời nhắc: hỏi **đủ tiền mua vàng không** → `simulate_gold_purchase`; hỏi **có nên / có lời / giá sẽ ra sao** → `refuse = investment_advice`.
- [x] Chạy test hai file.

**Đã làm 2026-12-02:** `gold_quantity.py`; mẫu `gold_quantity`, `gold_quantity_tail` và 4 danh sách mới trong `intent_cues.json` (chỉ thêm 15 dòng). 120/120 test planner, bộ đọc, từ vựng qua (chưa chạy full ai-service). Chưa thử với AI thật.

### Task 5: Định tuyến — cổng và chat

**Files:** Modify `app/data/agent_scope.json`, `app/data/intent_cues.json`, `app/services/transaction_parser.py`. Test: `test_agent_gate.py`, `test_chat_api.py`.

Thay đổi: bỏ cụm cấm `mua vàng`; thêm cụm cấm có dấu `nên mua vàng` (xin lời khuyên); thêm cụm trong phạm vi cho câu mua vàng; mẫu `agent_gold` để **câu hỏi** mua vàng trả ý định `ask_agent` (đứng trước đánh giá mua). Giữ cơ chế "cả câu không dấu" đã viết trong `gate.py`.

- [x] Test: "mua 2 chỉ vàng được không", "mua vang 20 trieu duoc khong" → qua cổng; chat trả `ask_agent`.
- [x] Test: "có nên mua vàng không", "co nen mua vang khong" → `investment_advice`.
- [x] Test: "mua 2 chỉ vàng 27 triệu" → `add_expense` hoặc `ambiguous_purchase` như hiện nay, **không** phải `ask_agent`.
- [x] Test: câu váng sữa, vang đỏ, "mua áo màu vàng 200k được không" → không `ask_agent`, không bị từ chối.
- [x] Sửa test cũ đang đòi chặn "mua vàng 20 triệu được không" (đổi chính sách có chủ ý).
- [x] Chạy test hai file.

**Đã làm 2026-12-02:** cụm cấm mới (có dấu): `nên mua vàng`, `mua vàng có lời/lãi`, `vàng có tăng/giảm/lên`, `vàng sẽ tăng/giảm`; cụm trong phạm vi: `mua vàng`, `chỉ vàng`, `cây vàng`, `lượng vàng`. Mẫu `agent_gold` (câu có dấu) và `agent_gold_plain` (câu không dấu) trong `intent_cues.json`; `_asks_about_gold` trong `transaction_parser.py`. Test cũ đổi có chủ ý: `test_agent_gate` (mua vàng 20 triệu nay trong phạm vi), `test_purchase_parser` (thay ví dụ "có nên mua vàng" bằng laptop). 792/792 test liên quan qua (chưa chạy full ai-service, chưa chạy `scripts/audit_overrides.py`).

**Khi triển khai (Task 6):** bản gieo chỉ THÊM dòng; phải tắt trong DB AI các cụm cấm cũ `mua vàng`, `nen mua vang khong` (và `mua vang`, `nen mua vang` nếu còn bật). Backend và ai-service phải lên cùng lúc: ai-service mới mà backend cũ thì câu mua vàng qua cổng nhưng không có công cụ vàng.

### Task 6: Triển khai và kiểm thật (hỏi trước)

- [x] Gắn nhãn image cũ của backend và ai-service; sao lưu DB (có dữ liệu cá nhân, không commit).
- [x] Build lại backend (chạy migration lên DB chung) và ai-service.
- [x] DB AI: tắt mọi cụm cấm cũ về mua vàng còn bật, trừ `nên mua vàng` (seed chỉ thêm, không tắt). Kiểm bản `intent_cues` admin đã kích hoạt có đè file JSON không.
- [x] Thử AI thật ≥ 20 câu (có dấu, không dấu, hỏi khả năng chi, xin lời khuyên, dự đoán giá), ghi đúng/sai từng câu. Câu xin lời khuyên bị trả lời như tư vấn = lỗi chặn phát hành.
- [ ] Thử trên điện thoại: thẻ hiện giá, nguồn, giờ cập nhật, câu cố định.
- [ ] Thử giá quá hạn trên stack thử bằng `maxQuoteAgeHours` nhỏ, không sửa dữ liệu DB chung.
- [x] Ghi kết quả vào `test-reports`.

**Đã làm 2026-12-02:** kết quả ở `test-reports/2026-12-02-gold-assistant/bao-cao.md`. Còn: thử trên điện thoại, thử giá quá hạn, Task 0 (thêm nguồn).

## Chưa làm trong plan này

Vàng nhẫn/nữ trang, giá mua lại (người dùng bán), biểu đồ giá, tin tức, nguồn chính thức cần JavaScript, nguồn thứ ba dự phòng, đổi lịch job.
