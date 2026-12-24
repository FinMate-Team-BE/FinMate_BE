"""Unit report Function503: IntentClassifier.predict — the most likely intent and its probability."""

import pytest

from app.services.intent_classifier import IntentClassifier

EXAMPLES = [
    ("ăn phở 45k", "add_expense"), ("mua cà phê 30k", "add_expense"), ("đổ xăng 50k", "add_expense"), ("trả tiền điện 300k", "add_expense"),
    ("nhận lương 15 triệu", "add_income"), ("được thưởng 2 triệu", "add_income"), ("mẹ cho 500k", "add_income"), ("nhận tiền lãi 100k", "add_income"),
    ("hôm nay trời đẹp", "out_of_scope"), ("bạn tên gì", "out_of_scope"), ("kể chuyện cười đi", "out_of_scope"), ("thời tiết thế nào", "out_of_scope"),
]

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "New spending sentence", "input": {"text": "ăn bún 40k"}, "expected": {"intent": "add_expense", "minConfidence": 0.7}},
    {"id": "UTCID02", "type": "N", "scenario": "New income sentence", "input": {"text": "nhận lương tháng 9 12 triệu"}, "expected": {"intent": "add_income", "minConfidence": 0.9}},
    {"id": "UTCID03", "type": "N", "scenario": "Small talk", "input": {"text": "trời hôm nay đẹp quá"}, "expected": {"intent": "out_of_scope", "minConfidence": 0.9}},
    {"id": "UTCID04", "type": "B", "scenario": "Typed without accents", "input": {"text": "an pho 45k"}, "expected": {"intent": "add_expense", "minConfidence": 0.9}},
    {"id": "UTCID05", "type": "B", "scenario": "Only digits leans to spending with low confidence", "input": {"text": "12345"}, "expected": {"intent": "add_expense", "minConfidence": 0.5}},
    {"id": "UTCID06", "type": "A", "scenario": "Unknown word", "input": {"text": "xyz"}, "expected": {"intent": "out_of_scope", "minConfidence": 0.9}},
    {"id": "UTCID07", "type": "A", "scenario": "Empty text", "input": {"text": ""}, "expected": {"intent": "out_of_scope", "minConfidence": 0.9}},
]


@pytest.fixture(scope="module")
def model():
    return IntentClassifier.train(EXAMPLES)


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_predict_report_case(case, model):
    e = case["expected"]

    intent, confidence = model.predict(case["input"]["text"])

    assert intent == e["intent"]
    assert e["minConfidence"] <= confidence <= 1.0
