"""Unit report Function508: market_extractor.extract_signals — send a capped article with allowed topics plus 'other', then parse."""

import json

import pytest

from app.bill.gemini import GeminiFailed
from app.services.market_extractor import MarketExtractionFailed, extract_signals

TOPICS = {"fuel": "giá xăng dầu", "electricity": "giá điện"}
REPLIES = {
    "fuel_up": json.dumps([{"topic": "fuel", "direction": "up", "fact_status": "actual", "change_percent": 2, "effective_date": None, "evidence": "Xăng tăng 2%."}]),
    "other": json.dumps([{"topic": "other", "direction": "down", "fact_status": "forecast", "change_percent": None, "effective_date": None, "evidence": "Giá rau có thể giảm."}]),
    "empty": "[]",
    "not_json": "xin lỗi",
}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Article about fuel", "input": {"titleLength": 20, "textLength": 100, "reply": "fuel_up", "fail": False}, "expected": {"signals": "fuel/up", "titleSent": 20, "textSent": 100}},
    {"id": "UTCID02", "type": "N", "scenario": "Price change outside the topics goes to 'other'", "input": {"titleLength": 20, "textLength": 100, "reply": "other", "fail": False}, "expected": {"signals": "other/down", "titleSent": 20, "textSent": 100}},
    {"id": "UTCID03", "type": "B", "scenario": "Title and text longer than the caps are cut", "input": {"titleLength": 600, "textLength": 25000, "reply": "empty", "fail": False}, "expected": {"signals": "", "titleSent": 500, "textSent": 20000}},
    {"id": "UTCID04", "type": "B", "scenario": "Title and text exactly at the caps", "input": {"titleLength": 500, "textLength": 20000, "reply": "empty", "fail": False}, "expected": {"signals": "", "titleSent": 500, "textSent": 20000}},
    {"id": "UTCID05", "type": "A", "scenario": "Model reply is not JSON", "input": {"titleLength": 20, "textLength": 100, "reply": "not_json", "fail": False}, "expected": {"outcome": "Error", "errorCode": "MarketExtractionFailed"}},
    {"id": "UTCID06", "type": "A", "scenario": "Model call fails", "input": {"titleLength": 20, "textLength": 100, "reply": "empty", "fail": True}, "expected": {"outcome": "Error", "errorCode": "GeminiFailed"}},
]


class FakeClient:
    def __init__(self, reply, fail):
        self.reply, self.fail, self.calls = reply, fail, []

    async def generate_text(self, prompt, schema):
        self.calls.append((prompt, schema))
        if self.fail:
            raise GeminiFailed("boom")
        return self.reply


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_extract_signals_report_case(case):
    i, e = case["input"], case["expected"]
    client = FakeClient(REPLIES[i["reply"]], i["fail"])
    title, text = "T" * i["titleLength"], "a" * i["textLength"]

    if e.get("outcome") == "Error":
        error = {"MarketExtractionFailed": MarketExtractionFailed, "GeminiFailed": GeminiFailed}[e["errorCode"]]
        with pytest.raises(error):
            await extract_signals(client, title, text, "2026-12-01", TOPICS)
        return

    signals = await extract_signals(client, title, text, "2026-12-01", TOPICS)

    assert ",".join(f"{s.topic}/{s.direction}" for s in signals) == e["signals"]
    prompt, schema = client.calls[0]
    article = json.loads(prompt[prompt.index('{"title"'):])
    assert (len(article["title"]), len(article["text"]), article["published_at"]) == (e["titleSent"], e["textSent"], "2026-12-01")
    assert schema["items"]["properties"]["topic"]["enum"] == ["fuel", "electricity", "other"]
