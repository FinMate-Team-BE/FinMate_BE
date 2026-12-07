# Tên đối tác trong thông báo ngân hàng — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (or subagent-driven-development). Steps use checkbox syntax.

**Goal:** Ghi chú chuyển khoản ("tra no") không còn thành tên đối tác; tên chỉ đặt khi có bằng chứng; AI làm lớp phụ có kiểm nguyên văn.

**Architecture:** Hàm thuần `counterparty_from_note` (luật, từ vựng ở `notification_vocab.json`) thay fallback "lấy cả ND" trong `Extractor._from_pattern`; mẫu `vietinbank_v4` đưa ND vào `description`; bước `ai_counterparty` chạy trước phân loại khi người dùng đã đồng ý AI; app hiện "Chưa rõ".

**Tech Stack:** ai-service Python 3.11 (pytest), Flutter.

**Spec:** `docs/superpowers/specs/2026-12-05-bank-notification-counterparty-design.md`

**Lệnh test ai-service:** `MSYS_NO_PATHCONV=1 docker run --rm -v "E:/Ki 9/Model AI/FinMate_BE/ai-service:/src" -w /src --entrypoint python finmate_be-ai-service -m pytest <file> -q`

## Global Constraints

- Từ vựng ở `ai-service/app/data/notification_vocab.json`; số cấu hình ở `settings`; không viết cứng từ khóa trong code (`test_no_vocabulary_in_code.py`).
- Không log nội dung thông báo, số tiền, tên. Chỉ loại lỗi.
- Không đụng dữ liệu cũ trong DB. Không rebuild stack 8080 khi chưa hỏi user. Commit khi user bảo, add từng file; trong thư mục BE còn thay đổi của người khác (thông báo Ops/Support) — không add.

## Review Focus

1. Tên người ở ghi chú mặc định vẫn ra: "LE MINH TUAN chuyen tien" → "LE MINH TUAN" (Task 1, 2).
2. VCB `CT tu … NGUYEN VAN A`, MB QR, MoMo, ZaloPay giữ đối tác có cấu trúc (Task 2).
3. "chuyen khoan tra no" không ra đối tác (Task 1).
4. AI trả tên không có trong ghi chú → bỏ (Task 3).
5. AI lỗi / chưa đồng ý AI → kết quả luật, không lỗi (Task 3).

---

### Task 1: `counterparty_from_note` + từ vựng

**Files:** Modify `ai-service/app/services/notification_vocab.py`, `ai-service/app/data/notification_vocab.json`; Test `ai-service/tests/unit/test_counterparty_from_note.py` (new).

**Interfaces:** Produces `notification_vocab.counterparty_from_note(note: str | None) -> str | None`. Vocab: `merchant_prefixes` bỏ `chuyen tien`, `chuyen khoan`, thêm `qr`; `merchant_suffixes` thêm `chuyen khoan`, `chuyển khoản`.

- [ ] **Step 1: test hỏng** (`test_counterparty_from_note.py`): `("LE MINH TUAN chuyen tien", "LE MINH TUAN")`, `("QR - LE XUAN THO Chuyen tien; tai iPay", "LE XUAN THO")`, `("TT QR HIGHLANDS COFFEE", "HIGHLANDS COFFEE")`, `("THANH TOAN hoa don EVN", "hoa don EVN")`, `("Le Minh Tuan chuyen khoan nhanh qua Zalo", "Le Minh Tuan")`; trả `None` cho `"tra no"`, `"tien com"`, `"Mua nuoc"`, `"0982815244_Mua com"`, `"chuyen khoan tra no"`, `"tra no chuyen tien"` (ứng viên "tra no" dính `debt_repayment_markers`), `"CONG TY ABC TRA LUONG THANG 8"`, `""`, `None`; `"NGUYEN VAN A 2 chuyen tien"` → `None` (có số).
- [ ] **Step 2:** chạy → FAIL (hàm chưa có).
- [ ] **Step 3:** cài đặt như spec: bỏ tiền tố nếu có; cắt từ cụm hậu tố; không tiền tố và không hậu tố → None; ứng viên rỗng, có chữ số, >6 chữ, hoặc chứa cụm `debt_repayment_markers`/`refund_markers` → None; cắt `MAX_MERCHANT_CHARS`. Sửa JSON.
- [ ] **Step 4:** chạy → PASS; chạy `test_no_vocabulary_in_code.py`, `test_notification_vocab*.py`.

### Task 2: Extractor dùng bằng chứng + mẫu `vietinbank_v4`

**Files:** Modify `ai-service/app/pipeline/stages/extractor.py`, `ai-service/app/data/provider_patterns.json`; sửa test cũ `tests/unit/test_provider_patterns.py`, `test_extractor.py` (hành vi cũ "lấy cả ND"); Test `ai-service/tests/unit/test_extractor_counterparty.py` (new).

**Interfaces:** `Extractor._from_pattern`: `merchant = _clean_merchant(matched.merchant_name) or notification_vocab.counterparty_from_note(matched.description)`; `extra_fields["counterparty_source"]` = `"pattern"` / `"rule"` khi có tên. `vietinbank_v4` (priority 4, cùng `package_name` `com.vietinbank.ipay`): regex như v3 nhưng ND → group `description`; mã tham chiếu `(?:CT\s+(?:DI|DEN):\s*|(?=\S*\d)(?=\S*[A-Za-z]))` → `provider_reference` (chỉ khi dài ≥ 14 nếu không có `CT DI/DEN:`).

- [ ] **Step 1: test hỏng**: qua `Extractor` + `PatternMatcher` nạp từ `provider_patterns.json`, VietinBank vào "tra no" → `merchant_name is None`, `description == "tra no"`, `extra_fields["provider_reference"] == "504T26C060RWGXW5"`; "LE MINH TUAN chuyen tien" → `"LE MINH TUAN"`; ra "QR - LE XUAN THO Chuyen tien; tai iPay" → `"LE XUAN THO"`; BIDV/TPBank/Agribank/VNPay/VCB v3/MB generic ghi chú "tra no" → `merchant_name is None`; VCB v4 vào → `"NGUYEN VAN A"`; MB QR "TT QR HIGHLANDS COFFEE" → `"HIGHLANDS COFFEE"`; MoMo nhận "từ NGUYEN VAN A" → `"NGUYEN VAN A"`; độ tin cậy mẫu VietinBank vẫn ≥ 0,85.
- [ ] **Step 2:** FAIL. **Step 3:** cài đặt. **Step 4:** chạy toàn bộ test ai-service liên quan (`test_extractor*.py`, `test_provider_patterns.py`, `test_pipeline*.py`, `test_orchestrator*.py`, test notification); sửa test cũ chỉ ở chỗ ghim hành vi cũ, ghi lý do trong sổ.

### Task 3: AI lớp phụ

**Files:** Create `ai-service/app/pipeline/stages/ai_counterparty.py`; Modify `ai-service/app/pipeline/orchestrator.py`, `ai-service/app/core/config.py`; Test `ai-service/tests/unit/test_ai_counterparty.py` (new).

**Interfaces:** `async def counterparty_with_ai(extraction: ExtractionOutcome, allow_ai: bool, deps: AiDeps | None, *, timeout: float) -> ExtractionOutcome`. Settings: `notification_ai_counterparty_enabled: bool = True`, `notification_ai_counterparty_min_cap_words: int = 2`. Gọi `deps.gemini.generate_text(prompt, schema)` với schema `{name: string|null}`.

- [ ] **Step 1: test hỏng** (Gemini giả): chưa đồng ý AI → không gọi, không đổi; `merchant_name` đã có → không gọi; ghi chú toàn chữ thường ("tra no") → không gọi; "NGUYEN VAN A tra no" + AI trả `"NGUYEN VAN A"` → `merchant_name == "NGUYEN VAN A"`, `extra_fields["counterparty_source"] == "ai"`; AI trả tên **không có** trong ghi chú → không đổi (Review Focus 4); AI trả tên có số / >6 chữ / chứa cụm trả nợ → bỏ; AI ném lỗi / quá hạn → không đổi (Review Focus 5); lời nhắc gửi đi **không chứa** số tiền, số dư, số tài khoản (kiểm chuỗi prompt).
- [ ] **Step 2:** FAIL. **Step 3:** cài đặt (dùng lại `_scrub`, `anonymize_body` của `ai_categorizer`; kiểm nguyên văn so `fold`, không phân biệt hoa thường; chuẩn hoá hậu kiểm bằng cùng luật của `counterparty_from_note`). Nối vào `orchestrator.py` ngay sau `Extractor.extract` và TRƯỚC `Categorizer`. **Step 4:** PASS + test pipeline.

### Task 4: App hiện "Chưa rõ"

**Files:** Modify `FinMate_FE/lib/features/transactions/presentation/widgets/draft_edit_sheet.dart` (`hintText: 'Chưa rõ'` ở ô "Cửa hàng / đối tác"); Test: test widget hiện có của `draft_edit_sheet` (tìm bằng `grep -l draft_edit_sheet test`) thêm một ca.

- [ ] Test hỏng: ô đối tác trống hiện hint "Chưa rõ"; có tên thì không. Cài đặt; `flutter test` file đó + `flutter analyze`.

### Task 5: Thử thật (hỏi user trước khi rebuild 8080)

- [ ] Rebuild `ai-service`, chạy 9 mẫu ngân hàng + 2 ca chat qua `/analyze`; ghi `test-reports/2026-12-05-counterparty/bao-cao.md`. Thử trên điện thoại nếu user cắm máy.
