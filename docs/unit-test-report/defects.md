# Observed unit-test defects

| Defect ID | Function | Status | Expected | Actual |
| --- | --- | --- | --- | --- |
| UT-LOAN-001 | Function100 — LoanInterest.Accrued | Open | 1 VND | 0 VND |

Principal = 100 VND, annual interest = 1%, start = 2026-01-01, calculation date = 2027-01-01, no repayments. The documented simple daily-interest formula gives `floor(100 × 0.01 × 365 / 365) = 1`. The executable assertion expects 1 and currently fails because the function returns 0.

Test: [LoanInterestTests.cs](../../backend/FinMate.Tests/Unit/Application/Loans/LoanInterestTests.cs), `Accrued_UsesElapsedDaysAndFloorsFractionalCents(elapsedDays: 365, expected: 1)`.

Reproduce from the repository root:

```powershell
.\runtest -Function 100
```

Keep this case marked **F** with Defect ID **UT-LOAN-001**. The command returns exit code 1 while retaining the native TRX, failure message and report mapping. Production behavior has not been changed; the monetary edge-case decision requires the user under repository AGENTS.md section 5. The machine-readable register is [defects.json](defects.json).
