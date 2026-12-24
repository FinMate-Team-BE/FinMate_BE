"""Shared fakes for unit report Function497-499 (config_documents)."""

from datetime import UTC, datetime
from types import SimpleNamespace

from sqlalchemy.exc import IntegrityError

from app.bill.rules_admin import RuleError
from app.services import config_documents as docs

FIXED = datetime(2026, 12, 1, 9, 0, tzinfo=UTC)


def fake_spec(preview=False, applied=None):
    def validate(content):
        if "bad" in content:
            raise RuleError(422, "invalid_document", "bad key")

    def run_preview(content):
        delta = content.get("delta", 0)
        return {"available": True, "delta": delta, "correct_before": 10, "correct_after": 10 + delta, "cases": 20}

    return docs.Spec("demo", "Demo", ("ai-service",), lambda: {"a": 1, "b": 2}, validate,
                     (lambda content: applied.append(content)) if applied is not None else None, run_preview if preview else None)


def row(version, status, content=None):
    return SimpleNamespace(id=f"id-{version}", name="demo", version=version, status=status, content=content or {"a": version},
                           note="note", created_by="actor", created_at=FIXED, activated_at=None)


class FakeSession:
    def __init__(self, scalars=(), rows=(), commit_error=False):
        self.scalar_results = list(scalars)
        self.rows = list(rows)
        self.commit_error = commit_error
        self.added, self.commits, self.rollbacks = [], 0, 0

    async def scalar(self, stmt):
        return self.scalar_results.pop(0)

    async def scalars(self, stmt):
        return SimpleNamespace(all=lambda: self.rows)

    def add(self, item):
        self.added.append(item)

    async def flush(self):
        pass

    async def commit(self):
        if self.commit_error:
            raise IntegrityError("insert", {}, Exception("duplicate"))
        self.commits += 1

    async def rollback(self):
        self.rollbacks += 1

    async def refresh(self, item):
        item.activated_at = FIXED if item.status == "active" else None
        item.created_at = FIXED
