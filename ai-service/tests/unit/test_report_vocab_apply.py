"""Unit report Function518: vocab.apply — rebuild the chat dictionary tables, swap them in, then notify subscribers; a bad document changes nothing."""

import pytest

from app.services import vocab

DOCS = {
    "two_groups": {"dining": {"kind": "expense", "label": "Ăn uống", "keywords": ["an", "pho"]}, "salary": {"kind": "income", "label": "Lương", "keywords": ["luong"]}},
    "weak": {"family": {"kind": "expense", "label": "Gia đình", "keywords": ["me"], "weak_keywords": ["cho con"]}},
    "no_keywords": {"other": {"kind": "expense", "label": "Khác", "keywords": []}},
    "bad_kind": {"dining": {"kind": "spend", "label": "Ăn uống", "keywords": ["an"]}},
    "missing_label": {"dining": {"kind": "expense", "keywords": ["an"]}},
}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Expense and income groups", "input": {"doc": "two_groups"}, "expected": {"keywords": "dining=an,pho;salary=luong", "categories": "dining", "incomes": "salary", "weak": "", "calls": 1}},
    {"id": "UTCID02", "type": "B", "scenario": "Weak keywords are keywords and also listed as weak", "input": {"doc": "weak"}, "expected": {"keywords": "family=me,cho con", "categories": "family", "incomes": "", "weak": "cho con", "calls": 1}},
    {"id": "UTCID03", "type": "B", "scenario": "Group without keywords keeps its label only", "input": {"doc": "no_keywords"}, "expected": {"keywords": "", "categories": "other", "incomes": "", "weak": "", "calls": 1}},
    {"id": "UTCID04", "type": "A", "scenario": "Unknown kind", "input": {"doc": "bad_kind"}, "expected": {"outcome": "Error", "errorCode": "ValueError"}},
    {"id": "UTCID05", "type": "A", "scenario": "Missing label", "input": {"doc": "missing_label"}, "expected": {"outcome": "Error", "errorCode": "ValueError"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_vocab_apply_report_case(case, monkeypatch):
    e = case["expected"]
    calls = []
    for name in ("CHAT_KEYWORDS", "CATEGORY_LABELS", "INCOME_LABELS", "WEAK_KEYWORDS", "_current"):
        monkeypatch.setattr(vocab, name, getattr(vocab, name))
    monkeypatch.setattr(vocab, "_listeners", [lambda: calls.append(vocab.current_data())])
    before = (vocab.CHAT_KEYWORDS, vocab.CATEGORY_LABELS, vocab.INCOME_LABELS, vocab.WEAK_KEYWORDS, vocab.current_data())
    doc = DOCS[case["input"]["doc"]]

    if e.get("outcome") == "Error":
        with pytest.raises(ValueError):
            vocab.apply(doc)
        assert (vocab.CHAT_KEYWORDS, vocab.CATEGORY_LABELS, vocab.INCOME_LABELS, vocab.WEAK_KEYWORDS, vocab.current_data()) == before
        assert calls == []
        return

    vocab.apply(doc)

    assert ";".join(f"{k}={','.join(v)}" for k, v in vocab.CHAT_KEYWORDS.items()) == e["keywords"]
    assert ",".join(vocab.CATEGORY_LABELS) == e["categories"] and ",".join(vocab.INCOME_LABELS) == e["incomes"]
    assert ",".join(sorted(vocab.WEAK_KEYWORDS)) == e["weak"]
    assert vocab.current_data() is doc and calls == [doc] * e["calls"]
