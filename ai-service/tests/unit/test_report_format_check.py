"""Unit report Function517: provider_formats.check_format — every reason a format cannot be activated yet (empty means ready)."""

import uuid
from types import SimpleNamespace

import pytest

from app.services import provider_formats

FORMAT_ID = uuid.UUID(int=9 << 120)
GOOD_REGEX = r"GD: (?P<sign>[+-])(?P<amount>[\d,]+)VND\|ND: (?P<description>.+)"
SAMPLE = "GD: -75,000VND|ND: TT QR HIGHLANDS"

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Pattern, field and matching sample", "input": {"patterns": "good", "fields": "amount", "samples": "match"}, "expected": {"problems": ""}},
    {"id": "UTCID02", "type": "N", "scenario": "Sample expects a different amount", "input": {"patterns": "good", "fields": "amount", "samples": "wrong_amount"}, "expected": {"problems": "mẫu #1 (khớp p1): amount_cents mong đợi 1, nhận 75000"}},
    {"id": "UTCID03", "type": "B", "scenario": "Field points at a group no pattern has", "input": {"patterns": "good", "fields": "amount,balance", "samples": "match"}, "expected": {"problems": "trường balance: không pattern nào có named group 'balance'"}},
    {"id": "UTCID04", "type": "B", "scenario": "Sample text matches no pattern", "input": {"patterns": "good", "fields": "amount", "samples": "no_match"}, "expected": {"problems": "mẫu #1: không pattern nào khớp"}},
    {"id": "UTCID05", "type": "A", "scenario": "No active pattern and no sample", "input": {"patterns": "", "fields": "", "samples": ""}, "expected": {"problems": "không có pattern nào đang bật | chưa có mẫu kiểm tra nào (cổng kích hoạt cần ít nhất một mẫu)"}},
    {"id": "UTCID06", "type": "A", "scenario": "Broken regex is reported and skipped", "input": {"patterns": "good,broken", "fields": "amount", "samples": "match"}, "expected": {"problems": "pattern p2: regex không biên dịch được"}},
]


def pattern(name, regex):
    return SimpleNamespace(id=uuid.uuid5(FORMAT_ID, name), pattern_name=name, regex=regex, transaction_type=None, priority=1, sample_text=None)


def field(key):
    return SimpleNamespace(field_key=key, maps_to={"amount": "amount_cents", "balance": "balance_after_cents"}[key], source_kind="regex_group", source_ref=key,
                           data_type="amount", normalizer="vnd_amount", is_required=key == "amount")


SAMPLES = {
    "match": SimpleNamespace(sample_text=SAMPLE, expected_fields={"amount_cents": 75000, "transaction_type": "debit"}),
    "wrong_amount": SimpleNamespace(sample_text=SAMPLE, expected_fields={"amount_cents": 1}),
    "no_match": SimpleNamespace(sample_text="hello", expected_fields={"amount_cents": 1}),
}


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_check_format_report_case(case, monkeypatch):
    i, e = case["input"], case["expected"]
    fmt = SimpleNamespace(id=FORMAT_ID, provider_key="mbbank", package_name="com.mbmobile", priority=100)
    regexes = {"good": GOOD_REGEX, "broken": r"(?P<amount>\d+"}
    patterns = [pattern(f"p{n}", regexes[k]) for n, k in enumerate(filter(None, i["patterns"].split(",")), start=1)]
    fields = [field(k) for k in filter(None, i["fields"].split(","))]
    samples = [SAMPLES[k] for k in filter(None, i["samples"].split(","))]

    async def fake_load(session, format_id):
        assert format_id == FORMAT_ID
        return fmt, patterns, fields, samples

    monkeypatch.setattr(provider_formats, "_load", fake_load)

    problems = await provider_formats.check_format(object(), FORMAT_ID)

    if not e["problems"]:
        assert problems == []
    else:
        wanted = e["problems"].split(" | ")
        assert len(problems) == len(wanted)
        assert all(p.startswith(w) for p, w in zip(problems, wanted))
