import pytest

import vinoc_omni
from vinoc_omni import ApiError, VinocError
from vinoc_omni.errors import error_from_response

from conftest import Reply, conformance

CASES = conformance("errors.json")["cases"]


@pytest.mark.parametrize("case", CASES, ids=lambda c: f"{c['status']}-{c['code']}")
def test_mapping(case):
    if "raw_body" in case:
        body = case["raw_body"]
    else:
        import json

        body = json.dumps(case["body"])
    err = error_from_response(case["status"], case.get("headers", {}), body)
    assert type(err).__name__ == case["class"]
    assert isinstance(err, ApiError) and isinstance(err, VinocError)
    assert err.status == case["status"] and err.code == case["code"]
    if "top_up" in case:
        assert err.top_up == case["top_up"]
    if "fields" in case:
        assert err.fields == case["fields"]
    if "retry_after" in case:
        assert err.retry_after == case["retry_after"]


@pytest.mark.parametrize("case", CASES, ids=lambda c: f"wire-{c['status']}-{c['code']}")
def test_mapping_over_the_wire(case, make_client, server):
    c = make_client(max_retries=0)
    if "raw_body" in case:
        server.reply(Reply(case["status"], raw=case["raw_body"], headers=case.get("headers")))
    else:
        server.reply(Reply(case["status"], case["body"], case.get("headers")))
    with pytest.raises(ApiError) as ei:
        c.raw("GET", "/x")
    assert type(ei.value).__name__ == case["class"] and ei.value.code == case["code"]
    assert getattr(vinoc_omni, case["class"]) is type(ei.value)


def test_truncated_non_envelope_and_no_headers_in_str():
    err = error_from_response(502, {"Authorization": "Basic SECRETSECRET", "X-Request-Id": "r1"}, "x" * 500)
    assert err.code == "http_502" and len(err.message) == 200
    assert "SECRET" not in str(err) and "SECRET" not in repr(err)
    assert "r1" in str(err)
