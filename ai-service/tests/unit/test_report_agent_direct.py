"""Unit report Function466: direct_route — familiar questions pick one tool; anything unclear returns None."""

import pytest

from app.agent.direct import direct_route

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Budget question picks budget_status", "input": {"text": "ngân sách ăn uống còn bao nhiêu"}, "expected": {"tool": "budget_status", "months": "none"}},
    {"id": "UTCID02", "type": "N", "scenario": "Goal question picks goals_progress", "input": {"text": "mục tiêu của tôi đến đâu rồi"}, "expected": {"tool": "goals_progress", "months": "none"}},
    {"id": "UTCID03", "type": "N", "scenario": "Due-soon question picks upcoming_items", "input": {"text": "hóa đơn nào sắp tới"}, "expected": {"tool": "upcoming_items", "months": "none"}},
    {"id": "UTCID04", "type": "N", "scenario": "This month's spending picks spending_summary for 1 month", "input": {"text": "tháng này tiêu nhiều nhất vào đâu"}, "expected": {"tool": "spending_summary", "months": "1"}},
    {"id": "UTCID05", "type": "N", "scenario": "Comparison picks compare_spending", "input": {"text": "so sánh chi tiêu tháng này với tháng trước"}, "expected": {"tool": "compare_spending", "months": "1"}},
    {"id": "UTCID06", "type": "N", "scenario": "Text without accents still matches", "input": {"text": "thang nay toi tieu nhieu nhat vao dau"}, "expected": {"tool": "spending_summary", "months": "1"}},
    {"id": "UTCID07", "type": "B", "scenario": "12 months is the longest accepted period", "input": {"text": "12 tháng qua mình chi vào đâu nhiều nhất"}, "expected": {"tool": "spending_summary", "months": "12"}},
    {"id": "UTCID08", "type": "B", "scenario": "13 months is outside the tool range", "input": {"text": "13 tháng qua mình chi vào đâu nhiều nhất"}, "expected": {"tool": "none", "months": "none"}},
    {"id": "UTCID09", "type": "B", "scenario": "1 month written as a number is accepted", "input": {"text": "1 tháng qua mình chi vào đâu nhiều nhất"}, "expected": {"tool": "spending_summary", "months": "1"}},
    {"id": "UTCID10", "type": "B", "scenario": "An amount of at least 1,000 VND goes to the planner", "input": {"text": "đặt hạn mức ăn uống 3 triệu"}, "expected": {"tool": "none", "months": "none"}},
    {"id": "UTCID11", "type": "A", "scenario": "Two tools at once go to the planner", "input": {"text": "ngân sách còn bao nhiêu và mục tiêu đến đâu rồi"}, "expected": {"tool": "none", "months": "none"}},
    {"id": "UTCID12", "type": "A", "scenario": "Spending without a period goes to the planner", "input": {"text": "tiêu nhiều nhất vào đâu"}, "expected": {"tool": "none", "months": "none"}},
    {"id": "UTCID13", "type": "A", "scenario": "Small talk goes to the planner", "input": {"text": "chào bạn"}, "expected": {"tool": "none", "months": "none"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_direct_route_report_case(case):
    route = direct_route(case["input"]["text"])

    expected = case["expected"]
    assert (route.tool if route else "none") == expected["tool"]
    assert (str(route.args["months"]) if route and "months" in route.args else "none") == expected["months"]
    if route and expected["months"] == "none":
        assert route.args == {}
