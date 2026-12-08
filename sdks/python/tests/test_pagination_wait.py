import json

import pytest

from vinoc_omni import VinocTimeoutError, paginate, paginate_pages

from conftest import Reply

AC = "AC3F9D1B6E0A4C2"


def test_paginate_three_pages_over_http(client, server):
    server.reply(
        Reply(200, {"data": [{"id": 1}, {"id": 2}], "next_cursor": "c2"}),
        Reply(200, {"data": [{"id": 3}], "next_cursor": "c3"}),
        Reply(200, {"data": [{"id": 4}], "next_cursor": None}),
    )
    items = list(paginate(client.numbers.numbers_list, ac=AC, limit=2))
    assert [i["id"] for i in items] == [1, 2, 3, 4]
    paths = [r["path"] for r in server.requests]
    assert paths[0].endswith("?limit=2") and paths[1].endswith("limit=2&cursor=c2") or "cursor=c2" in paths[1]
    assert "cursor=c3" in paths[2]


def test_paginate_lazy_max_items_and_repeated_cursor():
    calls = []

    def fn(cursor=None, **kw):
        calls.append(cursor)
        return {"data": [cursor or "first"], "next_cursor": "same"}

    assert len(list(paginate(fn))) == 2  # first page, then "same" once; the repeated cursor stops it
    calls.clear()
    assert list(paginate(fn, max_items=1)) == ["first"] and calls == [None]


def test_paginate_pages_objects():
    class P:
        def __init__(self, d, n):
            self.data, self.next_cursor = d, n

    pages = {None: P([1], "a"), "a": P([2], "")}
    out = list(paginate_pages(lambda cursor=None: pages[cursor]))
    assert [p.data for p in out] == [[1], [2]]


def wait_path(pn="+5215511111111"):
    return f"/api/v1/companies/{AC}/numbers/%2B5215511111111/messages:wait"


class FakeClock:
    def __init__(self):
        self.t = 0.0

    def __call__(self):
        return self.t


def clocked(client, clock):
    """Advance the fake clock by the long-poll seconds each request asked for."""
    orig = client.raw

    def raw(method, path, **kw):
        res = orig(method, path, **kw)
        clock.t += kw["query"]["timeout"]
        return res

    client.raw = raw


def test_long_poll_loops_on_timed_out(client, server):
    clock = FakeClock()
    clocked(client, clock)
    server.reply(
        Reply(200, {"timed_out": True, "data": None}),
        Reply(200, {"timed_out": True, "data": None}),
        Reply(200, {"timed_out": False, "data": {"id": "MO1", "body": "hi"}}),
    )
    msg = client.numbers.wait_for_message(AC, "+5215511111111", since="MO0", timeout=120, clock=clock)
    assert msg["id"] == "MO1"
    assert len(server.requests) == 3
    assert server.requests[0]["path"].startswith(wait_path() + "?since=MO0&timeout=25")


def test_long_poll_match_filter_continues_from_last_id(client, server):
    server.reply(
        Reply(200, {"timed_out": False, "data": {"id": "MO1", "body": "ads"}}),
        Reply(200, {"timed_out": False, "data": {"id": "MO2", "body": "Your code is 482913"}}),
    )
    msg = client.wait_for_message(AC, "+5215511111111", match=r"\d{6}")
    assert msg["id"] == "MO2"
    assert "since" not in server.requests[0]["path"]
    assert "since=MO1" in server.requests[1]["path"]


def test_long_poll_http_timeout_exceeds_poll(client, server):
    seen = []
    orig = client.raw
    client.raw = lambda m, p, **kw: (seen.append(kw["timeout"]), orig(m, p, **kw))[1]
    server.reply(Reply(200, {"timed_out": False, "data": {"id": "MO1", "body": "x"}}))
    client.wait_for_message(AC, "+5215511111111", poll_timeout=7)
    assert seen == [17]


def test_long_poll_overall_timeout(client, server):
    clock = FakeClock()
    clocked(client, clock)
    server.reply(*[Reply(200, {"timed_out": True, "data": None})] * 10)
    with pytest.raises(VinocTimeoutError):
        client.wait_for_message(AC, "+5215511111111", timeout=60, poll_timeout=25, clock=clock)
    asked = [int(r["path"].rsplit("timeout=", 1)[1]) for r in server.requests]
    assert asked == [25, 25, 10]


def test_wait_for_code_otp_candidates_and_regex(client, server):
    server.reply(
        Reply(200, {"timed_out": False, "data": {"id": "MO1", "body": "no digits here"}}),
        Reply(200, {"timed_out": False, "data": {"id": "MO2", "body": "x", "otp_candidates": ["778899"]}}),
    )
    assert client.numbers.wait_for_code(AC, "+5215511111111") == "778899"
    server.reply(Reply(200, {"timed_out": False, "data": {"id": "MO3", "body": "Codigo 4821 ok"}}))
    assert client.wait_for_code(AC, "+5215511111111") == "4821"
