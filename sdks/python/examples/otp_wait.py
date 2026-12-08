"""Wait for a one-time code arriving on a number (long poll)."""

import sys

from vinoc_omni import VinocClient, VinocTimeoutError

client = VinocClient()
ac = client.company_id
pn = sys.argv[1] if len(sys.argv) > 1 else "+5215511111111"

try:
    print("code:", client.wait_for_code(ac, pn, timeout=120))
except VinocTimeoutError:
    print("no code within 120 s")
