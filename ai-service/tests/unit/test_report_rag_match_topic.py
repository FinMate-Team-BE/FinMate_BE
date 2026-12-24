"""Unit report Function467: match_topic — topic with the most whole-phrase keyword hits; ties keep the earlier topic."""

import pytest

from app.agent.rag.candidates import match_topic

TOPICS = [
    ("savings", ["tiet kiem", "de danh"]),
    ("debt", ["vay", "no", "tra gop"]),
    ("budget", ["ngan sach", "han muc"]),
    ("empty", ["", "  "]),
]

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "One keyword picks its topic", "input": {"question": "làm sao để tiết kiệm mỗi tháng"}, "expected": {"topic": "savings"}},
    {"id": "UTCID02", "type": "N", "scenario": "Accent-free and upper-case text still match", "input": {"question": "TRA GOP dien thoai co nen khong"}, "expected": {"topic": "debt"}},
    {"id": "UTCID03", "type": "N", "scenario": "More hits win over the earlier topic", "input": {"question": "đi vay để trả góp có nên tiết kiệm trước"}, "expected": {"topic": "debt"}},
    {"id": "UTCID04", "type": "B", "scenario": "A tie keeps the earlier topic", "input": {"question": "tiết kiệm hay đi vay"}, "expected": {"topic": "savings"}},
    {"id": "UTCID05", "type": "B", "scenario": "Keyword at the very start and end of the question", "input": {"question": "ngân sách và hạn mức"}, "expected": {"topic": "budget"}},
    {"id": "UTCID06", "type": "B", "scenario": "A keyword inside a longer word does not match", "input": {"question": "nói chuyện với bạn"}, "expected": {"topic": "none"}},
    {"id": "UTCID07", "type": "B", "scenario": "Punctuation next to a keyword is ignored", "input": {"question": "nên đi vay?"}, "expected": {"topic": "debt"}},
    {"id": "UTCID08", "type": "A", "scenario": "No keyword matches", "input": {"question": "thời tiết hôm nay"}, "expected": {"topic": "none"}},
    {"id": "UTCID09", "type": "A", "scenario": "Empty question matches nothing", "input": {"question": ""}, "expected": {"topic": "none"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_match_topic_report_case(case):
    topic = match_topic(case["input"]["question"], TOPICS)

    assert (topic or "none") == case["expected"]["topic"]
