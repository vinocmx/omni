"""Search available Mexican numbers and buy the first one."""

from vinoc_omni import InsufficientBalanceError, PurchaseBody, VinocClient

client = VinocClient()
ac = client.company_id

available = client.numbers.numbers_available(ac=ac, country="MX", limit=5)
if not available.data:
    raise SystemExit("no numbers available")

chosen = available.data[0].e164
print("buying", chosen)
try:
    client.numbers.numbers_purchase(ac=ac, purchase_body=PurchaseBody(e164=chosen))
    print("purchased", chosen)
except InsufficientBalanceError as e:
    print("top up first:", e.top_up)
