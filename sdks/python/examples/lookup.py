"""Look up a phone number."""

import sys

from vinoc_omni import VinocClient

client = VinocClient()
number = sys.argv[1] if len(sys.argv) > 1 else "+5215522222222"
print(client.lookups.lookups_get(number=number))
