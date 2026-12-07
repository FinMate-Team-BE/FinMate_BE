FINMATE UNIT TEST REPORT: CODE AND EVIDENCE FIRST

The Excel report is maintained manually by its author. These commands do not
open, modify or format the Excel workbook.

Run from the FinMate_BE repository root in PowerShell:

    .\runtest

To check the new Function101–167 batch only:

    .\runtest -Scope last-sixty-seven

For one function:

    .\runtest -Function 1

This runs the actual C#, Python and Dart unit tests, matches each registered UTCID to
exactly one executed test result, verifies the reviewed source hashes, checks
the embedded fixture identity, and produces input/confirmation matrices for
Function1 through Function167. No browser, live database or external account is
needed for this scope.

English Markdown guides are copied to:
    D:/Capstone/outputs/unittest_function_guide/Function1.md ... Function167.md
The same directory contains checklist.md for all 167 functions. Read it before
continuing a batch. Check a function only after code review, execution, evidence
mapping and Markdown validation are complete. All 167 functions have registered executable report cases.
A checked function means its report is verified, including genuine F results. The workbook is still maintained manually by its author.
Read D:/Capstone/outputs/unittest_function_guide/AGENTS.md before editing guides
or their generator. Each function file contains only Condition, Confirm, Result
and Test code location. Condition/Confirm use one row per field, with distinct
values grouped in the Values cell, followed by O matrices with UTCID rows.
Result contains Type (N/A/B), actual P/F and Defect ID. README.md is a short index.
Detailed selectors, dates, review metadata and evidence remain in the run folder.

Requirements: .NET SDK capable of building net9.0 and the .NET 9 runtime.
The initial run may restore the project's existing NuGet dependencies.
Python unit tests use .venv-unit-report (Python 3.11). Recreate this environment
using uv and the existing service dependencies:

    uv venv .venv-unit-report --python 3.11
    uv pip install --python .venv-unit-report/Scripts/python.exe -r ai-service/requirements.txt "av>=14,<17" opencv-python-headless onnxruntime

av/onnxruntime are existing STT/OCR dependencies; OpenCV is the existing OCR
image dependency. Model inference is isolated with test doubles; these unit
checks do not measure Paddle/GIPFormer recognition accuracy or download models.
No test calls a live database, SePay, Gemini or the network.
Function146 invokes the original parser in the sibling FinMate_FE_Mobile repo
from backend/FinMate.Tests/Unit/MobileContracts; it does not copy or change
mobile application code. Dart must be on PATH (this machine also has the
D:/develop/flutter/bin/dart.bat fallback), and the mobile project's existing
.dart_tool/package_config.json must resolve its crypto dependency.


    .\runtest

The default scope is the whole 167-function catalog. Every listed function now
has registered cases. The known Function100 failure keeps the full run FAILED
(exit 1); its report evidence remains valid. No results are relabeled as P.

Exit codes:
  0  All selected functions have matched, executed, passing cases.
  1  One or more executed tests failed.
  2  Some selected functions still have no registered report cases.
  3  Build, source review lock, traceability or evidence verification failed.

Evidence is stored in artifacts/unit-test-report/<run-id>/:
  results.trx                 Native .NET results from the actual test run.
  native-results.json         Combined Python/Dart results (not synthetic TRX).
  *-service.junit.xml         Original pytest JUnit results.
  *-service.phases.json       Original pytest setup/call/teardown events.
  dart.native.jsonl           Original Dart checks and fixture hash traces.
  python-environment.txt      Python version and installed distributions.
  dart-environment.txt        Dart SDK and existing mobile package config.
  batch-*.trx                 Original native results when the Windows command
                              length requires more than one execution batch.
  cases.csv / cases.json      UTCID, input, expected checks, observed P/F,
                              source file, test name and SHA-256 references.
  functions.csv               Results and N/A/B totals for the full catalog.
  guides/FunctionN-guide.txt  English values and references for manual entry.
  guides/FunctionN-matrix.tsv Condition/Confirm O matrices and Result rows.
  markdown/FunctionN.md       The same reviewed case data in Markdown.
  source-lock.json            The reviewed source snapshot used by the run.
  resolved-dependencies.json  Exact NuGet resolution for the test build.
  environment.txt            SDK, runtime and operating-system information.
  summary.json               Scope, pending functions, source state and totals.
  artifact-sha256.json        Checksums for the generated evidence files.

artifacts/unit-test-report/latest.json points to the latest attempt, including
a failed attempt. Do not use an older passing result for newer source code.

CASE SOURCES

1. reviewed-linked-test:
   Existing test methods and their InlineData are reused. Their data summaries,
   asserted checks and exact test selectors were reviewed against source. The
   source lock detects changes; it does not replace that semantic review.

2. executable-fixture:
   New tests read their inputs and expected outcome fields from the embedded
   Fixtures/UnitReport/report-cases.json file. Each execution emits its case ID
   and the embedded fixture SHA-256; runtest rejects a different fixture.

The supporting dummy BCrypt hash check is executed but is not a report case
for LoginCommandHandler.HandleAsync.

TEMPLATE RULES

Use one sheet per function. Use one UTCID column per executable test instance;
each InlineData row is a separate instance. Retain N/A/B as a data classification
independent of P/F. Under the supplied guideline, an accepted limit value is B;
a value outside that limit is A. A test expecting an exception passes when the
assertions verify that exception and the required effects.

The LOC convention is physical lines from the public method declaration through
its closing brace, including comments and blank lines. Private called helpers
are not added to that public method's LOC. This convention is recorded in
functions.json and must remain consistent across the report.

Remove sample markers/results and unused UTCID headers before filling a sheet.
Insert Condition/Confirm rows and UTCID columns as needed, and extend every
count formula. The largest current sheet has 41 cases (Function18).

All 167 functions have 1257 report cases plus one supporting BCrypt test.
Function101–167 add 360 cases: 231 C#, 121 Python and 8 Dart.
Function51–100 add 354 reviewed report cases: 353 P and 1 F.
Function100 contains open defect UT-LOAN-001 (expected interest 1 VND, actual
0 VND). See defects.md and defects.json. The assertion is retained and commands
including Function100 return exit code 1. A valid failed result is evidence,
not a source/traceability error. Defect IDs are emitted only for failed cases
linked to the defect register. Batches are split by test method,
with filters below the Windows command-length limit; results.trx combines the
unaltered native result nodes and totals. Verification compares every combined
name, outcome, runtime trace and timestamp with its original batch result.
Redundant cases were merged in their original unit suites. Domain-only consent
tests reside in Unit/Domain, outside the handler report counts. Catalog checks
reject duplicate purposes and identical input/confirmation records; a semantic
source review is still required to detect equivalence with different wording.

Fill Created By and Executed By truthfully. Copy execution dates from the run
you are reporting; generated dates use UTC+07:00. Do not invent defect IDs,
application log messages or HTTP status assertions for handler-only tests.

REVIEWING CHANGES

After changing a test, fixture, selector, classification or locked production
file, inspect its inputs and assertions and update the corresponding catalog.
Only after that review, run:

    .\scripts\Update-UnitReportLock.ps1 -Reviewed
    .\runtest

Never refresh the lock merely to dismiss a test failure or a mapping mismatch.
Adding a new function also requires extending the runner for its actual test
framework before its results can enter the report.

To check that invalid evidence is rejected after a mapped report run:

    .\scripts\Test-UnitReportVerification.ps1

The results demonstrate correspondence for the listed cases. They do not claim
100% statement/branch coverage or complete verification of all business rules.
