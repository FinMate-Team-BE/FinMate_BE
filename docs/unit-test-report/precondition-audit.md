# Precondition review — 167 functions

Reviewed: 167 functions. Updated: 114 functions / 806 case descriptions. No separate precondition needed: 53 functions.

Preconditions describe setup before the call: record status, caller role/permission, ownership and configured limits. Each O matrix selects the prerequisites for its UTCID. A negative test uses its actual invalid state; a missing record has no invented status.

Handler/service tests use prepared caller IDs and stubbed access checks. They do not establish a browser login session. Request arguments remain in Condition; stored status/role values appear once under Precondition. Raw fixture inputs are retained unchanged for execution.

## Examples

| Case | Preconditions |
| --- | --- |
| Function110.UTCID01 | Approval request status = Pending.; Caller group role = Owner. |
| Function110.UTCID03 | Approval request status = Approved.; Caller group role = Owner. |
| Function150.UTCID01 | Forecast draft status = Pending approval.; Caller role = OpsManager. |
| Function150.UTCID04 | Forecast draft status = Cancelled.; Caller role = OpsManager. |
| Function161.UTCID01 | Support ticket status = In progress.; Caller role = Staff. |
| Function162.UTCID01 | Support access request status = Pending.; Caller is the ticket requester. |

## Findings

- Split long descriptions into short setup statements, each at most 18 words.
- Apply common role/permission setup to both positive and negative cases.
- Show initial workflow statuses under Precondition, including invalid states.
- Respect missing records, stale version overrides and disabled features.
- Keep expected outputs in Confirm, including deadline formatting assertions.
- Make Owner and ContributeGoals access setup explicit in the group tests.
- Keep standalone calculations and self-contained parser cases free of artificial login requirements.

## Function decisions

| Function | Decision | Example |
| --- | --- | --- |
| [Function1](D:/Capstone/outputs/unittest_function_guide/Function1.md) | Updated | Current terms version = 4. |
| [Function2](D:/Capstone/outputs/unittest_function_guide/Function2.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function3](D:/Capstone/outputs/unittest_function_guide/Function3.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function4](D:/Capstone/outputs/unittest_function_guide/Function4.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function5](D:/Capstone/outputs/unittest_function_guide/Function5.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function6](D:/Capstone/outputs/unittest_function_guide/Function6.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function7](D:/Capstone/outputs/unittest_function_guide/Function7.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function8](D:/Capstone/outputs/unittest_function_guide/Function8.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function9](D:/Capstone/outputs/unittest_function_guide/Function9.md) | Updated | Current terms version = 4. |
| [Function10](D:/Capstone/outputs/unittest_function_guide/Function10.md) | Updated | Current terms version = 4. |
| [Function11](D:/Capstone/outputs/unittest_function_guide/Function11.md) | Updated | OTP length = 6 digits. |
| [Function12](D:/Capstone/outputs/unittest_function_guide/Function12.md) | Updated | OTP lifetime = 10 minutes. |
| [Function13](D:/Capstone/outputs/unittest_function_guide/Function13.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function14](D:/Capstone/outputs/unittest_function_guide/Function14.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function15](D:/Capstone/outputs/unittest_function_guide/Function15.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function16](D:/Capstone/outputs/unittest_function_guide/Function16.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function17](D:/Capstone/outputs/unittest_function_guide/Function17.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function18](D:/Capstone/outputs/unittest_function_guide/Function18.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function19](D:/Capstone/outputs/unittest_function_guide/Function19.md) | Updated | Transaction status = Draft. |
| [Function20](D:/Capstone/outputs/unittest_function_guide/Function20.md) | Updated | Transaction status = Confirmed. |
| [Function21](D:/Capstone/outputs/unittest_function_guide/Function21.md) | Updated | Transaction status = Confirmed. |
| [Function22](D:/Capstone/outputs/unittest_function_guide/Function22.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function23](D:/Capstone/outputs/unittest_function_guide/Function23.md) | Updated | Original transaction = Confirmed Debit of 50,000 VND. |
| [Function24](D:/Capstone/outputs/unittest_function_guide/Function24.md) | Updated | Stored transaction = Confirmed Credit of 50,000 VND. |
| [Function25](D:/Capstone/outputs/unittest_function_guide/Function25.md) | Updated | Stored transaction = Confirmed Credit. |
| [Function26](D:/Capstone/outputs/unittest_function_guide/Function26.md) | Updated | Reference time = 2026-11-13 12:00 (UTC+07). |
| [Function27](D:/Capstone/outputs/unittest_function_guide/Function27.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function28](D:/Capstone/outputs/unittest_function_guide/Function28.md) | Updated | Both transactions use Vcb. |
| [Function29](D:/Capstone/outputs/unittest_function_guide/Function29.md) | Updated | First transaction status = Confirmed. |
| [Function30](D:/Capstone/outputs/unittest_function_guide/Function30.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function31](D:/Capstone/outputs/unittest_function_guide/Function31.md) | Updated | Account types: Vcb = Bank, Momo = EWallet, Cash = Cash. |
| [Function32](D:/Capstone/outputs/unittest_function_guide/Function32.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function33](D:/Capstone/outputs/unittest_function_guide/Function33.md) | Updated | Transaction status = Confirmed. |
| [Function34](D:/Capstone/outputs/unittest_function_guide/Function34.md) | Updated | Original amount = 900,000 VND. |
| [Function35](D:/Capstone/outputs/unittest_function_guide/Function35.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function36](D:/Capstone/outputs/unittest_function_guide/Function36.md) | Updated | Negative item amounts represent discount rows. |
| [Function37](D:/Capstone/outputs/unittest_function_guide/Function37.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function38](D:/Capstone/outputs/unittest_function_guide/Function38.md) | Updated | Total monthly budget is selected. |
| [Function39](D:/Capstone/outputs/unittest_function_guide/Function39.md) | Updated | Initial budget and period limits = 1,000,000 VND. |
| [Function40](D:/Capstone/outputs/unittest_function_guide/Function40.md) | Updated | Source limit = 3,000,000 VND; spending = 1,000,000 VND. |
| [Function41](D:/Capstone/outputs/unittest_function_guide/Function41.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function42](D:/Capstone/outputs/unittest_function_guide/Function42.md) | Updated | Default thresholds = 70% and 90%. |
| [Function43](D:/Capstone/outputs/unittest_function_guide/Function43.md) | Updated | Alert thresholds = 70%, 90% and 100%. |
| [Function44](D:/Capstone/outputs/unittest_function_guide/Function44.md) | Updated | Existing alert time = 1970-01-01 00:00 UTC. |
| [Function45](D:/Capstone/outputs/unittest_function_guide/Function45.md) | Updated | Budget limit = 1,000,000 VND. |
| [Function46](D:/Capstone/outputs/unittest_function_guide/Function46.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function47](D:/Capstone/outputs/unittest_function_guide/Function47.md) | Updated | Budget alerts are enabled. |
| [Function48](D:/Capstone/outputs/unittest_function_guide/Function48.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function49](D:/Capstone/outputs/unittest_function_guide/Function49.md) | Updated | Saving goal status = Active. |
| [Function50](D:/Capstone/outputs/unittest_function_guide/Function50.md) | Updated | Saving goal status = Draft. |
| [Function51](D:/Capstone/outputs/unittest_function_guide/Function51.md) | Updated | Saving goal status = Active. |
| [Function52](D:/Capstone/outputs/unittest_function_guide/Function52.md) | Updated | Saving goal status = Active. |
| [Function53](D:/Capstone/outputs/unittest_function_guide/Function53.md) | Updated | Test time = 2026-11-01 00:00 UTC. |
| [Function54](D:/Capstone/outputs/unittest_function_guide/Function54.md) | Updated | Amounts are in VND. |
| [Function55](D:/Capstone/outputs/unittest_function_guide/Function55.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function56](D:/Capstone/outputs/unittest_function_guide/Function56.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function57](D:/Capstone/outputs/unittest_function_guide/Function57.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function58](D:/Capstone/outputs/unittest_function_guide/Function58.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function59](D:/Capstone/outputs/unittest_function_guide/Function59.md) | Updated | Method roles: main = Primary, tool = Supporting, both = Both. |
| [Function60](D:/Capstone/outputs/unittest_function_guide/Function60.md) | Updated | cash_flow role = Primary; version = 3. |
| [Function61](D:/Capstone/outputs/unittest_function_guide/Function61.md) | Updated | User method status = Active. |
| [Function62](D:/Capstone/outputs/unittest_function_guide/Function62.md) | Updated | User method status = Active. |
| [Function63](D:/Capstone/outputs/unittest_function_guide/Function63.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function64](D:/Capstone/outputs/unittest_function_guide/Function64.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function65](D:/Capstone/outputs/unittest_function_guide/Function65.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function66](D:/Capstone/outputs/unittest_function_guide/Function66.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function67](D:/Capstone/outputs/unittest_function_guide/Function67.md) | Updated | Test time = 2026-09-11 12:00 UTC. |
| [Function68](D:/Capstone/outputs/unittest_function_guide/Function68.md) | Updated | Reference date = 2026-11-02. |
| [Function69](D:/Capstone/outputs/unittest_function_guide/Function69.md) | Updated | Reference date = 2026-11-02. |
| [Function70](D:/Capstone/outputs/unittest_function_guide/Function70.md) | Updated | Reference date = 2026-11-02. |
| [Function71](D:/Capstone/outputs/unittest_function_guide/Function71.md) | Updated | Reference date = 2026-11-02. |
| [Function72](D:/Capstone/outputs/unittest_function_guide/Function72.md) | Updated | Month length = 30 days. |
| [Function73](D:/Capstone/outputs/unittest_function_guide/Function73.md) | Updated | Occurrence and loan amounts default to 2,000,000 VND. |
| [Function74](D:/Capstone/outputs/unittest_function_guide/Function74.md) | Updated | Budget period = 2026-11-01 to 2026-11-30. |
| [Function75](D:/Capstone/outputs/unittest_function_guide/Function75.md) | Updated | Reference date = 2026-11-02. |
| [Function76](D:/Capstone/outputs/unittest_function_guide/Function76.md) | Updated | Reference date = 2026-11-02. |
| [Function77](D:/Capstone/outputs/unittest_function_guide/Function77.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function78](D:/Capstone/outputs/unittest_function_guide/Function78.md) | Updated | Reference date = 2026-11-02. |
| [Function79](D:/Capstone/outputs/unittest_function_guide/Function79.md) | Updated | Reference date = 2026-11-02. |
| [Function80](D:/Capstone/outputs/unittest_function_guide/Function80.md) | Updated | Reference date = 2026-11-02. |
| [Function81](D:/Capstone/outputs/unittest_function_guide/Function81.md) | Updated | Reference date = 2026-11-10. |
| [Function82](D:/Capstone/outputs/unittest_function_guide/Function82.md) | Updated | Time zone = UTC+07:00. |
| [Function83](D:/Capstone/outputs/unittest_function_guide/Function83.md) | Updated | Reference date = 2026-11-02. |
| [Function84](D:/Capstone/outputs/unittest_function_guide/Function84.md) | Updated | Reference date = 2026-11-02. |
| [Function85](D:/Capstone/outputs/unittest_function_guide/Function85.md) | Updated | Reference date = 2026-11-02. |
| [Function86](D:/Capstone/outputs/unittest_function_guide/Function86.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function87](D:/Capstone/outputs/unittest_function_guide/Function87.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function88](D:/Capstone/outputs/unittest_function_guide/Function88.md) | Updated | Recurring item status = Suggested. |
| [Function89](D:/Capstone/outputs/unittest_function_guide/Function89.md) | Updated | Recurring item status = Active. |
| [Function90](D:/Capstone/outputs/unittest_function_guide/Function90.md) | Updated | Recurring item status = Paused. |
| [Function91](D:/Capstone/outputs/unittest_function_guide/Function91.md) | Updated | Recurring item status = Active. |
| [Function92](D:/Capstone/outputs/unittest_function_guide/Function92.md) | Updated | Installment status = Active. |
| [Function93](D:/Capstone/outputs/unittest_function_guide/Function93.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function94](D:/Capstone/outputs/unittest_function_guide/Function94.md) | Updated | Transaction status = Confirmed. |
| [Function95](D:/Capstone/outputs/unittest_function_guide/Function95.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function96](D:/Capstone/outputs/unittest_function_guide/Function96.md) | Updated | Loan status = Settled. |
| [Function97](D:/Capstone/outputs/unittest_function_guide/Function97.md) | Updated | Loan status = Settled. |
| [Function98](D:/Capstone/outputs/unittest_function_guide/Function98.md) | Updated | Test time = 2026-11-15 09:00 (UTC+07). |
| [Function99](D:/Capstone/outputs/unittest_function_guide/Function99.md) | Updated | Test time = 2026-11-15 09:00 (UTC+07). |
| [Function100](D:/Capstone/outputs/unittest_function_guide/Function100.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function101](D:/Capstone/outputs/unittest_function_guide/Function101.md) | Updated | Reminder window = 3 days before the due date. |
| [Function102](D:/Capstone/outputs/unittest_function_guide/Function102.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function103](D:/Capstone/outputs/unittest_function_guide/Function103.md) | Updated | Caller email is verified. |
| [Function104](D:/Capstone/outputs/unittest_function_guide/Function104.md) | Updated | Caller email is verified. |
| [Function105](D:/Capstone/outputs/unittest_function_guide/Function105.md) | Updated | Initial caller group role = Owner. |
| [Function106](D:/Capstone/outputs/unittest_function_guide/Function106.md) | Updated | Initial caller group role = Member. |
| [Function107](D:/Capstone/outputs/unittest_function_guide/Function107.md) | Updated | Initial caller group role = Owner. |
| [Function108](D:/Capstone/outputs/unittest_function_guide/Function108.md) | Updated | Transaction type = Debit; status = Confirmed. |
| [Function109](D:/Capstone/outputs/unittest_function_guide/Function109.md) | Updated | Transaction type = Debit; status = Confirmed. |
| [Function110](D:/Capstone/outputs/unittest_function_guide/Function110.md) | Updated | Approval request status = Pending. |
| [Function111](D:/Capstone/outputs/unittest_function_guide/Function111.md) | Updated | Approval request status = Pending. |
| [Function112](D:/Capstone/outputs/unittest_function_guide/Function112.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function113](D:/Capstone/outputs/unittest_function_guide/Function113.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function114](D:/Capstone/outputs/unittest_function_guide/Function114.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function115](D:/Capstone/outputs/unittest_function_guide/Function115.md) | Updated | Caller is a group member. |
| [Function116](D:/Capstone/outputs/unittest_function_guide/Function116.md) | Updated | Initial negative episode = 2. |
| [Function117](D:/Capstone/outputs/unittest_function_guide/Function117.md) | Updated | Source transaction status = Confirmed. |
| [Function118](D:/Capstone/outputs/unittest_function_guide/Function118.md) | Updated | Source transaction status = Confirmed. |
| [Function119](D:/Capstone/outputs/unittest_function_guide/Function119.md) | Updated | Group goal status = Active. |
| [Function120](D:/Capstone/outputs/unittest_function_guide/Function120.md) | Updated | Test time = 2026-10-14 15:30 (UTC+07). |
| [Function121](D:/Capstone/outputs/unittest_function_guide/Function121.md) | Updated | Test time = 2026-10-17 15:30 (UTC+07). |
| [Function122](D:/Capstone/outputs/unittest_function_guide/Function122.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function123](D:/Capstone/outputs/unittest_function_guide/Function123.md) | Updated | Test time = 2026-10-17 15:30 (UTC+07). |
| [Function124](D:/Capstone/outputs/unittest_function_guide/Function124.md) | Updated | Category keyword dictionaries are loaded. |
| [Function125](D:/Capstone/outputs/unittest_function_guide/Function125.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function126](D:/Capstone/outputs/unittest_function_guide/Function126.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function127](D:/Capstone/outputs/unittest_function_guide/Function127.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function128](D:/Capstone/outputs/unittest_function_guide/Function128.md) | Updated | Bank notification patterns are loaded. |
| [Function129](D:/Capstone/outputs/unittest_function_guide/Function129.md) | Updated | Category knowledge is stubbed. |
| [Function130](D:/Capstone/outputs/unittest_function_guide/Function130.md) | Updated | category_budget role = Primary. |
| [Function131](D:/Capstone/outputs/unittest_function_guide/Function131.md) | Updated | Finance scope rules are loaded. |
| [Function132](D:/Capstone/outputs/unittest_function_guide/Function132.md) | Updated | Allowed tools = forecast_goal and get_assumptions. |
| [Function133](D:/Capstone/outputs/unittest_function_guide/Function133.md) | Updated | Evidence balance = 1,500,000 VND. |
| [Function134](D:/Capstone/outputs/unittest_function_guide/Function134.md) | Updated | Income segment = Stable. |
| [Function135](D:/Capstone/outputs/unittest_function_guide/Function135.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function136](D:/Capstone/outputs/unittest_function_guide/Function136.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function137](D:/Capstone/outputs/unittest_function_guide/Function137.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function138](D:/Capstone/outputs/unittest_function_guide/Function138.md) | Updated | OCR text boxes are prepared. |
| [Function139](D:/Capstone/outputs/unittest_function_guide/Function139.md) | Updated | OCR text boxes are prepared. |
| [Function140](D:/Capstone/outputs/unittest_function_guide/Function140.md) | Updated | OCR text boxes use the prepared receipt layout. |
| [Function141](D:/Capstone/outputs/unittest_function_guide/Function141.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function142](D:/Capstone/outputs/unittest_function_guide/Function142.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function143](D:/Capstone/outputs/unittest_function_guide/Function143.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function144](D:/Capstone/outputs/unittest_function_guide/Function144.md) | Updated | Audio duration limit = 60 seconds. |
| [Function145](D:/Capstone/outputs/unittest_function_guide/Function145.md) | Updated | Audio decoder is stubbed. |
| [Function146](D:/Capstone/outputs/unittest_function_guide/Function146.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function147](D:/Capstone/outputs/unittest_function_guide/Function147.md) | Updated | Notification package = bank.package. |
| [Function148](D:/Capstone/outputs/unittest_function_guide/Function148.md) | Updated | QR intent status = Pending. |
| [Function149](D:/Capstone/outputs/unittest_function_guide/Function149.md) | Updated | Forecast draft status = Draft. |
| [Function150](D:/Capstone/outputs/unittest_function_guide/Function150.md) | Updated | Forecast draft status = Pending approval. |
| [Function151](D:/Capstone/outputs/unittest_function_guide/Function151.md) | Updated | Forecast draft status = Pending approval. |
| [Function152](D:/Capstone/outputs/unittest_function_guide/Function152.md) | Updated | Forecast draft status = Pending approval. |
| [Function153](D:/Capstone/outputs/unittest_function_guide/Function153.md) | Updated | Forecast draft status = Draft. |
| [Function154](D:/Capstone/outputs/unittest_function_guide/Function154.md) | Updated | No paid subscription period is active. |
| [Function155](D:/Capstone/outputs/unittest_function_guide/Function155.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function156](D:/Capstone/outputs/unittest_function_guide/Function156.md) | Updated | Subscription order status = Paid. |
| [Function157](D:/Capstone/outputs/unittest_function_guide/Function157.md) | Updated | Subscription order status = Paid. |
| [Function158](D:/Capstone/outputs/unittest_function_guide/Function158.md) | No additional precondition needed | Inputs describe the required setup; no separate session/configuration is used. |
| [Function159](D:/Capstone/outputs/unittest_function_guide/Function159.md) | Updated | Day offsets use the same UTC test time. |
| [Function160](D:/Capstone/outputs/unittest_function_guide/Function160.md) | Updated | Test time = 2026-12-07 00:00 UTC. |
| [Function161](D:/Capstone/outputs/unittest_function_guide/Function161.md) | Updated | Support ticket status = In progress. |
| [Function162](D:/Capstone/outputs/unittest_function_guide/Function162.md) | Updated | Support access request status = Pending. |
| [Function163](D:/Capstone/outputs/unittest_function_guide/Function163.md) | Updated | Support access request status = Pending. |
| [Function164](D:/Capstone/outputs/unittest_function_guide/Function164.md) | Updated | Support access request status = Approved. |
| [Function165](D:/Capstone/outputs/unittest_function_guide/Function165.md) | Updated | Time zone = UTC+07:00. |
| [Function166](D:/Capstone/outputs/unittest_function_guide/Function166.md) | Updated | Data request status = Open. |
| [Function167](D:/Capstone/outputs/unittest_function_guide/Function167.md) | Updated | Data request status = Open. |

## Verification

Run: `20261207T123440120Z-e2441c`. All 167 Markdown files and 6945 Condition O marks match the executed catalog. 17 evidence checks passed.
The 1,257 report cases retain their IDs, executable inputs, expected assertions, N/A/B types and selectors. Actual results remain 1,256 P and 1 F (UT-LOAN-001 at Function100).
Evidence: [D:/Capstone/FinMate_BE/artifacts/unit-test-report/20261207T123440120Z-e2441c](D:/Capstone/FinMate_BE/artifacts/unit-test-report/20261207T123440120Z-e2441c).
