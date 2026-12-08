"""Idempotency keys."""

from __future__ import annotations

import re
import uuid

HEADER = "Idempotency-Key"
_VALID = re.compile(r"^[A-Za-z0-9\-_.:]{8,128}$")


def new_idempotency_key() -> str:
    """Return a fresh UUID v4 string (valid for the API: 8-128 chars of ``[A-Za-z0-9-_.:]``)."""
    return str(uuid.uuid4())


def is_valid_idempotency_key(key: str) -> bool:
    return isinstance(key, str) and _VALID.match(key) is not None
