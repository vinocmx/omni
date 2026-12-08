"""Long-poll helpers for ``GET /companies/{ac}/numbers/{pn}/messages:wait`` (OTP flow).

Written over ``client.raw`` so they work whether or not the endpoint is in the generated code.
Also reachable as ``client.wait_for_message`` / ``client.wait_for_code`` and ``client.numbers.wait_for_*``.
"""

from __future__ import annotations

import datetime as _dt
import math
import re
import time
from typing import Any, Callable, Dict, Optional, Pattern, Union
from urllib.parse import quote

from .errors import VinocTimeoutError

Match = Union[None, str, Pattern[str], Callable[[Dict[str, Any]], bool]]
DEFAULT_CODE_PATTERN = r"\d{4,8}"


def _matches(match: Match, msg: Dict[str, Any]) -> bool:
    if match is None:
        return True
    if callable(match):
        return bool(match(msg))
    pat = re.compile(match) if isinstance(match, str) else match
    return pat.search(str(msg.get("body") or "")) is not None


def _since(v: Any) -> Optional[str]:
    if isinstance(v, _dt.datetime):
        return v.isoformat()
    return v


def wait_for_message(
    client: Any,
    ac: str,
    pn: str,
    *,
    since: Any = None,
    timeout: float = 120.0,
    poll_timeout: float = 25.0,
    match: Match = None,
    clock: Callable[[], float] = time.monotonic,
) -> Dict[str, Any]:
    """Wait for the next inbound message on number ``pn``; returns the message dict.

    Raises ``VinocTimeoutError`` when ``timeout`` seconds pass without a (matching) message.
    ``match`` is a predicate ``msg -> bool`` or a regex searched in ``body``; non-matching messages are skipped
    (the next request continues from that message's id, so nothing is seen twice).
    """
    start = clock()
    cursor = _since(since)
    path = f"/companies/{quote(str(ac), safe='')}/numbers/{quote(str(pn), safe='')}/messages:wait"
    while True:
        remaining = timeout - (clock() - start)
        if remaining <= 0:
            raise VinocTimeoutError(f"no matching message within {timeout:g}s")
        secs = max(1, min(30, int(math.ceil(min(poll_timeout, remaining)))))
        res = client.raw(
            "GET",
            path,
            query={"since": cursor, "timeout": secs},
            timeout=secs + 10,
        )
        msg = res.get("data") if isinstance(res, dict) else None
        if not msg or (isinstance(res, dict) and res.get("timed_out")):
            continue
        if _matches(match, msg):
            return msg
        cursor = msg.get("id") or msg.get("message_id") or cursor


def _code_of(msg: Dict[str, Any], rx: Pattern[str]) -> Optional[str]:
    cands = msg.get("otp_candidates")
    if isinstance(cands, list) and cands:
        return str(cands[0])
    m = rx.search(str(msg.get("body") or ""))
    return m.group(0) if m else None


def wait_for_code(
    client: Any,
    ac: str,
    pn: str,
    *,
    since: Any = None,
    timeout: float = 120.0,
    pattern: Union[str, Pattern[str]] = DEFAULT_CODE_PATTERN,
    poll_timeout: float = 25.0,
    clock: Callable[[], float] = time.monotonic,
) -> str:
    """Wait for a message carrying a code; returns the first ``otp_candidates`` entry or first ``pattern`` match."""
    rx = re.compile(pattern) if isinstance(pattern, str) else pattern
    msg = wait_for_message(
        client,
        ac,
        pn,
        since=since,
        timeout=timeout,
        poll_timeout=poll_timeout,
        match=lambda m: _code_of(m, rx) is not None,
        clock=clock,
    )
    code = _code_of(msg, rx)
    assert code is not None
    return code
