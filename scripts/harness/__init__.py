# ============================================================================
# ファイル名 : __init__.py
# 機能概要   : JinraiFTPD 実プロセス向け統合セキュリティ・負荷試験ハーネスパッケージ
# 作成者     : momo-i
# 作成日     : 2026-12-30
# 更新日     : 2026-12-30
# ============================================================================

from dataclasses import asdict, dataclass, field
from typing import Any


@dataclass
class TestResult:
    """単一セキュリティまたは負荷試験項目の実行結果を保持します。"""

    test_id: str
    name: str
    expected: str
    actual: str
    status: str  # PASS | FAIL | SKIP
    details: dict[str, Any] = field(default_factory=dict)

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


def percentile(values: list[float], pct: float) -> float:
    """昇順補間なし(nearest-rank)でパーセンタイル値を算出します。"""
    if not values:
        return 0.0
    ordered = sorted(values)
    idx = int(round((pct / 100.0) * (len(ordered) - 1)))
    idx = max(0, min(len(ordered) - 1, idx))
    return round(ordered[idx], 2)

