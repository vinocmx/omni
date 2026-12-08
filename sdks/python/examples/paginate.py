"""Iterate every number of a company, page after page."""

from vinoc_omni import VinocClient, paginate

client = VinocClient()
for n in paginate(client.numbers.numbers_list, ac=client.company_id, limit=100, max_items=1000):
    print(n)
