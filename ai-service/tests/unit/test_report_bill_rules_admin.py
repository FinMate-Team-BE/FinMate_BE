"""Unit report Function476-478: rules_admin.upsert_brand, create_keyword and revert — input checks, audit rows and one commit per change."""

import uuid
from datetime import datetime, timezone

import pytest

from app.bill.rules_admin import RuleError, create_keyword, revert, upsert_brand
from app.db.models.bill import BillBrand, BillItemCache, BillKeyword, BillRuleAudit

ACTOR = "f" * 64
NOW = datetime(2026, 12, 7, 3, 0, tzinfo=timezone.utc)
KEYWORD_ID = uuid.UUID(int=7)

UPSERT_CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "A new brand is created with a normalized key", "input": {"brandKey": "Highlands  Coffee", "category": "dining", "display": "Highlands", "existing": "none"}, "expected": {"outcome": "Success", "action": "create", "key": "highlands coffee", "display": "Highlands", "isActive": "true"}},
    {"id": "UTCID02", "type": "N", "scenario": "An existing brand is updated and keeps its on/off state", "input": {"brandKey": "highlands coffee", "category": "dining", "display": "Highlands", "existing": "inactive"}, "expected": {"outcome": "Success", "action": "update", "key": "highlands coffee", "display": "Highlands", "isActive": "false"}},
    {"id": "UTCID03", "type": "B", "scenario": "A blank display name falls back to the key", "input": {"brandKey": "Phúc Long", "category": "dining", "display": " ", "existing": "none"}, "expected": {"outcome": "Success", "action": "create", "key": "phuc long", "display": "phuc long", "isActive": "true"}},
    {"id": "UTCID04", "type": "B", "scenario": "A display name of 120 characters is accepted", "input": {"brandKey": "Phúc Long", "category": "dining", "display": "x*120", "existing": "none"}, "expected": {"outcome": "Success", "action": "create", "key": "phuc long", "display": "x*120", "isActive": "true"}},
    {"id": "UTCID05", "type": "A", "scenario": "A display name of 121 characters is refused", "input": {"brandKey": "Phúc Long", "category": "dining", "display": "x*121", "existing": "none"}, "expected": {"outcome": "RuleError", "errorCode": "display_too_long", "status": 422}},
    {"id": "UTCID06", "type": "A", "scenario": "A blank brand key is refused", "input": {"brandKey": "   ", "category": "dining", "display": "Highlands", "existing": "none"}, "expected": {"outcome": "RuleError", "errorCode": "blank_key", "status": 422}},
    {"id": "UTCID07", "type": "A", "scenario": "An unknown category is refused", "input": {"brandKey": "Highlands", "category": "food", "display": "Highlands", "existing": "none"}, "expected": {"outcome": "RuleError", "errorCode": "invalid_category", "status": 422}},
]

KEYWORD_CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "A new keyword takes the category's priority", "input": {"kind": "merchant", "category": "dining", "keyword": "Lẩu Nướng", "existing": "none", "others": "", "priority": "5"}, "expected": {"outcome": "Success", "action": "create", "keyword": "lau nuong", "priority": 5, "warnings": ""}},
    {"id": "UTCID02", "type": "N", "scenario": "A keyword in a category without keywords gets priority 100", "input": {"kind": "product", "category": "housing", "keyword": "tiền nhà", "existing": "none", "others": "", "priority": "null"}, "expected": {"outcome": "Success", "action": "create", "keyword": "tien nha", "priority": 100, "warnings": ""}},
    {"id": "UTCID03", "type": "N", "scenario": "A switched-off keyword is switched back on", "input": {"kind": "merchant", "category": "dining", "keyword": "lau nuong", "existing": "inactive", "others": "", "priority": "5"}, "expected": {"outcome": "Success", "action": "activate", "keyword": "lau nuong", "priority": 9, "warnings": ""}},
    {"id": "UTCID04", "type": "B", "scenario": "A 3-letter keyword is saved with a warning", "input": {"kind": "merchant", "category": "dining", "keyword": "Phở", "existing": "none", "others": "", "priority": "5"}, "expected": {"outcome": "Success", "action": "create", "keyword": "pho", "priority": 5, "warnings": "short_keyword"}},
    {"id": "UTCID05", "type": "B", "scenario": "The same keyword in another category is saved with a warning", "input": {"kind": "merchant", "category": "dining", "keyword": "cafe sach", "existing": "none", "others": "shopping,entertainment", "priority": "5"}, "expected": {"outcome": "Success", "action": "create", "keyword": "cafe sach", "priority": 5, "warnings": "same_keyword_other_category"}},
    {"id": "UTCID06", "type": "B", "scenario": "A keyword of 60 characters is accepted", "input": {"kind": "merchant", "category": "dining", "keyword": "a*60", "existing": "none", "others": "", "priority": "5"}, "expected": {"outcome": "Success", "action": "create", "keyword": "a*60", "priority": 5, "warnings": ""}},
    {"id": "UTCID07", "type": "A", "scenario": "A keyword of 61 characters is refused", "input": {"kind": "merchant", "category": "dining", "keyword": "a*61", "existing": "none", "others": "", "priority": "5"}, "expected": {"outcome": "RuleError", "errorCode": "keyword_too_long", "status": 422}},
    {"id": "UTCID08", "type": "A", "scenario": "An active duplicate is refused", "input": {"kind": "merchant", "category": "dining", "keyword": "lau nuong", "existing": "active", "others": "", "priority": "5"}, "expected": {"outcome": "RuleError", "errorCode": "duplicate", "status": 409}},
    {"id": "UTCID09", "type": "A", "scenario": "Chat keywords cannot be edited here", "input": {"kind": "chat", "category": "dining", "keyword": "lau nuong", "existing": "none", "others": "", "priority": "5"}, "expected": {"outcome": "RuleError", "errorCode": "invalid_kind", "status": 422}},
    {"id": "UTCID10", "type": "A", "scenario": "A keyword without letters is refused", "input": {"kind": "merchant", "category": "dining", "keyword": "123", "existing": "none", "others": "", "priority": "5"}, "expected": {"outcome": "RuleError", "errorCode": "keyword_without_letters", "status": 422}},
]

REVERT_CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "A brand update goes back to its earlier values", "input": {"resource": "brand", "before": "dining", "row": "present"}, "expected": {"outcome": "Success", "state": "category=dining active=true"}},
    {"id": "UTCID02", "type": "N", "scenario": "A brand that was created is switched off, not deleted", "input": {"resource": "brand", "before": "null", "row": "present"}, "expected": {"outcome": "Success", "state": "category=shopping active=false"}},
    {"id": "UTCID03", "type": "N", "scenario": "A keyword that was created is switched off", "input": {"resource": "keyword", "before": "null", "row": "present"}, "expected": {"outcome": "Success", "state": "active=false"}},
    {"id": "UTCID04", "type": "N", "scenario": "A keyword switch-off is undone", "input": {"resource": "keyword", "before": "active", "row": "present"}, "expected": {"outcome": "Success", "state": "active=true"}},
    {"id": "UTCID05", "type": "B", "scenario": "A remembered item that was created is deleted", "input": {"resource": "item_cache", "before": "null", "row": "present"}, "expected": {"outcome": "Success", "state": "deleted"}},
    {"id": "UTCID06", "type": "B", "scenario": "A remembered item deleted since is recreated from before", "input": {"resource": "item_cache", "before": "groceries", "row": "missing"}, "expected": {"outcome": "Success", "state": "category=groceries"}},
    {"id": "UTCID07", "type": "A", "scenario": "An unknown history entry is not found", "input": {"resource": "missing", "before": "null", "row": "present"}, "expected": {"outcome": "RuleError", "errorCode": "not_found", "status": 404}},
    {"id": "UTCID08", "type": "A", "scenario": "A brand that no longer exists is not found", "input": {"resource": "brand", "before": "dining", "row": "missing"}, "expected": {"outcome": "RuleError", "errorCode": "not_found", "status": 404}},
    {"id": "UTCID09", "type": "A", "scenario": "Gemini instructions cannot be reverted", "input": {"resource": "ai_instruction", "before": "null", "row": "present"}, "expected": {"outcome": "RuleError", "errorCode": "not_revertable", "status": 422}},
]


def expand(value):
    if "*" in value:
        char, count = value.split("*")
        return char * int(count)
    return value


class Result:
    def __init__(self, value):
        self.value = value

    def scalar_one_or_none(self):
        return self.value

    def scalar_one(self):
        return self.value

    def scalars(self):
        return self

    def all(self):
        return self.value


class FakeSession:
    """Trả lần lượt các kết quả đã định cho từng lệnh SELECT; flush/refresh điền giá trị mặc định như DB."""

    def __init__(self, *results):
        self.results = list(results)
        self.added: list = []
        self.deleted: list = []
        self.commits = 0

    async def execute(self, statement):
        return Result(self.results.pop(0))

    def add(self, row):
        self.added.append(row)

    async def delete(self, row):
        self.deleted.append(row)

    async def flush(self):
        for row in self.added:
            if isinstance(row, BillKeyword) and row.id is None:
                row.id = KEYWORD_ID
            if isinstance(row, (BillBrand, BillKeyword)) and row.is_active is None:
                row.is_active = True

    async def refresh(self, row):
        if not isinstance(getattr(row, "updated_at", None), datetime):
            row.updated_at = NOW

    async def commit(self):
        self.commits += 1

    def audits(self):
        return [r for r in self.added if isinstance(r, BillRuleAudit)]


def assert_error(error, expected):
    assert (error.status, error.code) == (expected["status"], expected["errorCode"])


@pytest.mark.parametrize("case", UPSERT_CASES, ids=[c["id"] for c in UPSERT_CASES])
async def test_upsert_brand_report_case(case):
    i, e = case["input"], case["expected"]
    existing = None if i["existing"] == "none" else BillBrand(brand_key="highlands coffee", category_slug="shopping", display_name="Old", whole_word=False,
                                                               is_active=i["existing"] == "active", source="seed", updated_at=NOW)
    session = FakeSession(existing)

    async def act():
        return await upsert_brand(session, i["brandKey"], category_slug=i["category"], display_name=expand(i["display"]), whole_word=True, actor=ACTOR, reason="test")

    if e["outcome"] != "Success":
        with pytest.raises(RuleError) as error:
            await act()
        assert_error(error.value, e)
        assert session.commits == 0 and session.audits() == []
        return

    result = await act()
    assert (result["brand_key"], result["display_name"], result["category_slug"]) == (e["key"], expand(e["display"]), i["category"])
    assert result["whole_word"] is True and result["source"] == "admin"
    assert str(result["is_active"]).lower() == e["isActive"]
    (audit,) = session.audits()
    assert (audit.action, audit.resource, audit.actor_hash) == (e["action"], "brand", ACTOR)
    assert (audit.before is None) == (e["action"] == "create")
    assert session.commits == 1


@pytest.mark.parametrize("case", KEYWORD_CASES, ids=[c["id"] for c in KEYWORD_CASES])
async def test_create_keyword_report_case(case):
    i, e = case["input"], case["expected"]
    existing = None if i["existing"] == "none" else BillKeyword(id=KEYWORD_ID, kind=i["kind"], category_slug=i["category"], keyword="lau nuong",
                                                                 category_priority=9, is_active=i["existing"] == "active", source="seed")
    others = [o for o in i["others"].split(",") if o]
    priority = None if i["priority"] == "null" else int(i["priority"])
    session = FakeSession(existing, others, priority)

    async def act():
        return await create_keyword(session, kind=i["kind"], category_slug=i["category"], keyword=expand(i["keyword"]), actor=ACTOR)

    if e["outcome"] != "Success":
        with pytest.raises(RuleError) as error:
            await act()
        assert_error(error.value, e)
        assert session.commits == 0 and session.audits() == []
        return

    result = await act()
    assert (result["keyword"], result["category_priority"], result["is_active"]) == (expand(e["keyword"]), e["priority"], True)
    assert ",".join(w["code"] for w in result["warnings"]) == e["warnings"]
    if others:
        assert result["warnings"][0]["categories"] == sorted(others)
    (audit,) = session.audits()
    assert (audit.action, audit.resource_key) == (e["action"], str(KEYWORD_ID))
    assert session.commits == 1


@pytest.mark.parametrize("case", REVERT_CASES, ids=[c["id"] for c in REVERT_CASES])
async def test_revert_report_case(case):
    i, e = case["input"], case["expected"]
    resource = i["resource"]
    before = {
        ("brand", "dining"): {"category_slug": "dining", "display_name": "Highlands", "whole_word": False, "is_active": True, "source": "seed"},
        ("keyword", "active"): {"is_active": True},
        ("item_cache", "groceries"): {"category_slug": "groceries", "hits": 3},
    }.get((resource, i["before"]))
    key = str(KEYWORD_ID) if resource == "keyword" else "highlands coffee"
    entry = None if resource == "missing" else BillRuleAudit(id=uuid.uuid4(), resource=resource, resource_key=key, action="update", before=before, after={}, actor_hash=ACTOR)
    row = None
    if i["row"] == "present":
        row = {
            "brand": BillBrand(brand_key=key, category_slug="shopping", display_name="New", whole_word=True, is_active=True, source="admin", updated_at=NOW),
            "keyword": BillKeyword(id=KEYWORD_ID, kind="merchant", category_slug="dining", keyword="lau", category_priority=1, is_active=i["before"] == "null", source="admin"),
            "item_cache": BillItemCache(item_key=key, category_slug="dining", hits=1, source="admin", updated_at=NOW),
        }.get(resource)
    session = FakeSession(entry, row)

    async def act():
        return await revert(session, uuid.uuid4(), actor=ACTOR, reason="undo")

    if e["outcome"] != "Success":
        with pytest.raises(RuleError) as error:
            await act()
        assert_error(error.value, e)
        assert session.commits == 0
        return

    result = await act()
    state = result["state"]
    text = ("deleted" if state is None else
            f"category={state['category_slug']} active={str(state['is_active']).lower()}" if resource == "brand" else
            f"active={str(state['is_active']).lower()}" if resource == "keyword" else f"category={state['category_slug']}")
    assert text == e["state"]
    assert (session.deleted != []) == (e["state"] == "deleted")
    (audit,) = session.audits()
    assert (audit.action, audit.after) == ("revert", state)
    assert session.commits == 1
