from datetime import datetime

import pytest

from app.services.goal_parser import parse_deadline
from app.services.transaction_parser import VN


@pytest.mark.parametrize("phrase,expected,past", [
    ("truoc 31/12/2028", "2028-12-31", False),
    ("truoc 31/2/2028", None, False),
    ("nam 2024", "2024-12-31", True),
    ("khong co thoi han", None, False),
])
def test_deadline_direct(phrase, expected, past):
    result = parse_deadline(phrase, datetime(2026, 12, 7, 10, 0, tzinfo=VN))
    assert (result.when.strftime("%Y-%m-%d") if result.when else None) == expected
    assert result.past is past
