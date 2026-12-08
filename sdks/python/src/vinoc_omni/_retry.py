"""Retry policy: which failures are retried and how long to wait. Pure logic, no I/O (sleep/jitter are injected)."""

from __future__ import annotations

import email.utils
import time
from typing import Callable, Optional

RETRY_STATUSES = frozenset({429, 500, 502, 503, 504})
SAFE_METHODS = frozenset({"GET", "HEAD", "PUT", "DELETE", "OPTIONS"})
BASE_DELAY = 0.5


def parse_retry_after(value: Optional[str], now: Optional[float] = None) -> Optional[float]:
    """``Retry-After`` as seconds: delta-seconds or HTTP-date. None when absent or unparsable."""
    if value is None:
        return None
    value = value.strip()
    if not value:
        return None
    try:
        secs = float(value)
        return secs if secs >= 0 else None
    except ValueError:
        pass
    try:
        dt = email.utils.parsedate_to_datetime(value)
    except (TypeError, ValueError):
        return None
    if dt is None:
        return None
    return max(0.0, dt.timestamp() - (time.time() if now is None else now))


class RetryPolicy:
    def __init__(
        self,
        max_retries: int = 3,
        max_retry_delay: float = 30.0,
        sleep: Callable[[float], None] = time.sleep,
        jitter: Optional[Callable[[], float]] = None,
    ) -> None:
        import random

        self.max_retries = max(0, int(max_retries))
        self.max_retry_delay = float(max_retry_delay)
        self.sleep = sleep
        self.jitter = jitter or random.random

    @staticmethod
    def is_safe(method: str, has_idempotency_key: bool) -> bool:
        return method.upper() in SAFE_METHODS or has_idempotency_key

    def should_retry_status(self, status: int, method: str, has_key: bool, attempt: int) -> bool:
        if attempt >= self.max_retries or status not in RETRY_STATUSES:
            return False
        return status == 429 or self.is_safe(method, has_key)

    def should_retry_error(self, method: str, has_key: bool, attempt: int) -> bool:
        return attempt < self.max_retries and self.is_safe(method, has_key)

    def delay(self, attempt: int, retry_after: Optional[float] = None) -> float:
        """Seconds to wait before retry number ``attempt + 1`` (attempt counts from 0)."""
        if retry_after is not None:
            return min(retry_after, self.max_retry_delay)
        cap = min(self.max_retry_delay, BASE_DELAY * (2**attempt))
        return self.jitter() * cap
