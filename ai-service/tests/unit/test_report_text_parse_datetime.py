"""Unit report Function520: text_utils.parse_datetime — bank date/time formats to Vietnam time, year inferred without jumping ahead."""

from datetime import datetime, timedelta, timezone

import pytest

from app.utils.text_utils import parse_datetime

VN = timezone(timedelta(hours=7))
REFERENCES = {"sep": datetime(2026, 9, 9, 3, 30, tzinfo=timezone.utc), "newyear": datetime(2026, 1, 1, 0, 10, tzinfo=VN)}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "ISO date and time", "input": {"raw": "2026-09-09T10:28:15", "reference": "sep"}, "expected": {"value": "2026-09-09T10:28:15"}},
    {"id": "UTCID02", "type": "N", "scenario": "Day/month/year then time", "input": {"raw": "09/09/2026 10:28", "reference": "sep"}, "expected": {"value": "2026-09-09T10:28:00"}},
    {"id": "UTCID03", "type": "N", "scenario": "Time then day/month/year", "input": {"raw": "10:28 09/09/2026", "reference": "sep"}, "expected": {"value": "2026-09-09T10:28:00"}},
    {"id": "UTCID04", "type": "B", "scenario": "Two-digit year with dashes", "input": {"raw": "09-09-26 10:28", "reference": "sep"}, "expected": {"value": "2026-09-09T10:28:00"}},
    {"id": "UTCID05", "type": "B", "scenario": "Semicolon between date and time with seconds", "input": {"raw": "09/09/2026;10:28:05", "reference": "sep"}, "expected": {"value": "2026-09-09T10:28:05"}},
    {"id": "UTCID06", "type": "B", "scenario": "Day/month only takes the reference year", "input": {"raw": "09/09 10:28", "reference": "sep"}, "expected": {"value": "2026-09-09T10:28:00"}},
    {"id": "UTCID07", "type": "B", "scenario": "31/12 received on 1 January is last year", "input": {"raw": "31/12 23:50", "reference": "newyear"}, "expected": {"value": "2025-12-31T23:50:00"}},
    {"id": "UTCID08", "type": "B", "scenario": "Date without time is midnight", "input": {"raw": "09/09/2026", "reference": "sep"}, "expected": {"value": "2026-09-09T00:00:00"}},
    {"id": "UTCID09", "type": "A", "scenario": "Impossible date", "input": {"raw": "32/13/2026 10:00", "reference": "sep"}, "expected": {"value": "None"}},
    {"id": "UTCID10", "type": "A", "scenario": "Text without a date", "input": {"raw": "hello", "reference": "sep"}, "expected": {"value": "None"}},
    {"id": "UTCID11", "type": "A", "scenario": "Empty text", "input": {"raw": "", "reference": "sep"}, "expected": {"value": "None"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_parse_datetime_report_case(case):
    i, e = case["input"], case["expected"]

    result = parse_datetime(i["raw"], REFERENCES[i["reference"]])

    assert result == (None if e["value"] == "None" else datetime.fromisoformat(e["value"]).replace(tzinfo=VN))
