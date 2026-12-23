"""đổi loại 6 danh mục con của Thu nhập sang ``income``

Các dòng này được đồng bộ khi backend còn gửi chúng là ``expense``. Đồng bộ sau đó gửi ``income`` và bị từ chối cả lô (409) vì API không cho đổi ``kind``.
Chỉ sửa dòng đang là ``expense``; DB chưa có các slug này thì không làm gì. Bước lùi để trống: ``expense`` là giá trị sai, không khôi phục.

Revision ID: 0042
Revises: 0041
"""
from typing import Sequence, Union

from alembic import op

revision: str = '0042'
down_revision: Union[str, Sequence[str], None] = '0041'
branch_labels: Union[str, Sequence[str], None] = None
depends_on: Union[str, Sequence[str], None] = None


def upgrade() -> None:
    op.execute(
        "UPDATE kb_categories SET kind = 'income' WHERE kind = 'expense' AND slug IN "
        "('income_allowance', 'income_bonus', 'income_investment', 'income_salary', 'income_side', 'income_temporary')"
    )


def downgrade() -> None:
    pass
