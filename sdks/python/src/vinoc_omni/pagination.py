"""Cursor pagination for every list endpoint (``{data, next_cursor}`` + ``?limit=&cursor=``)."""

from __future__ import annotations

from typing import Any, Callable, Iterator, Optional, Set


def _get(page: Any, name: str) -> Any:
    if isinstance(page, dict):
        return page.get(name)
    return getattr(page, name, None)


def paginate_pages(
    fn: Callable[..., Any], max_pages: Optional[int] = None, **params: Any
) -> Iterator[Any]:
    """Yield whole pages. ``fn(**params, cursor=...)`` performs one page request.

    Stops when ``next_cursor`` is empty or when a cursor repeats (never loops forever).
    """
    cursor: Optional[str] = params.pop("cursor", None)
    seen: Set[str] = set()
    pages = 0
    while True:
        page = fn(cursor=cursor, **params)
        yield page
        pages += 1
        nxt = _get(page, "next_cursor")
        if not nxt or nxt in seen or nxt == cursor:
            return
        if max_pages is not None and pages >= max_pages:
            return
        seen.add(nxt)
        cursor = nxt


def paginate(
    fn: Callable[..., Any], max_items: Optional[int] = None, **params: Any
) -> Iterator[Any]:
    """Yield items lazily across pages, e.g. ``paginate(client.numbers.numbers_list, ac="AC...", limit="100")``."""
    if max_items is not None and max_items <= 0:
        return
    count = 0
    for page in paginate_pages(fn, **params):
        for item in _get(page, "data") or []:
            yield item
            count += 1
            if max_items is not None and count >= max_items:
                return
