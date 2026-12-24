"""Unit report Function500: dates.parse_when — day words and numeric dates, never in the future."""

from datetime import datetime, timedelta, timezone

import pytest

from app.services.dates import parse_when

VN = timezone(timedelta(hours=7))
NOW = datetime(2026, 10, 10, 15, 0, tzinfo=VN)

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Yesterday at noon", "input": {"text": "hôm qua ăn phở"}, "expected": {"value": "2026-10-09T12:00", "span": "0-7"}},
    {"id": "UTCID02", "type": "N", "scenario": "This morning at 08:00", "input": {"text": "sáng nay cà phê"}, "expected": {"value": "2026-10-10T08:00", "span": "0-8"}},
    {"id": "UTCID03", "type": "N", "scenario": "Day and month in numbers", "input": {"text": "ngày 5/10"}, "expected": {"value": "2026-10-05T12:00", "span": "0-9"}},
    {"id": "UTCID04", "type": "N", "scenario": "Day and month in words", "input": {"text": "ngày 5 tháng 10"}, "expected": {"value": "2026-10-05T12:00", "span": "0-15"}},
    {"id": "UTCID05", "type": "B", "scenario": "Today keeps the current time", "input": {"text": "hôm nay"}, "expected": {"value": "2026-10-10T15:00", "span": "0-7"}},
    {"id": "UTCID06", "type": "B", "scenario": "Two days ago", "input": {"text": "hôm kia"}, "expected": {"value": "2026-10-08T12:00", "span": "0-7"}},
    {"id": "UTCID07", "type": "B", "scenario": "Last night at 19:00", "input": {"text": "tối qua"}, "expected": {"value": "2026-10-09T19:00", "span": "0-7"}},
    {"id": "UTCID08", "type": "A", "scenario": "Pronoun 'tôi' is not 'tối'", "input": {"text": "tôi qua quán"}, "expected": {"value": "None", "span": ""}},
    {"id": "UTCID09", "type": "A", "scenario": "Tonight is still in the future", "input": {"text": "tối nay"}, "expected": {"value": "None", "span": ""}},
    {"id": "UTCID10", "type": "A", "scenario": "A future date is ignored", "input": {"text": "ngày 20/10"}, "expected": {"value": "None", "span": ""}},
    {"id": "UTCID11", "type": "A", "scenario": "A sale label without 'ngày' is not a date", "input": {"text": "giảm 20/10"}, "expected": {"value": "None", "span": ""}},
    {"id": "UTCID12", "type": "A", "scenario": "An impossible date", "input": {"text": "ngày 31/2"}, "expected": {"value": "None", "span": ""}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_parse_when_report_case(case):
    e = case["expected"]

    result = parse_when(case["input"]["text"], NOW)

    if e["value"] == "None":
        assert result is None
        return
    assert result.value == datetime.fromisoformat(e["value"]).replace(tzinfo=VN)
    assert f"{result.start}-{result.end}" == e["span"]
