"""Create a short link and list the company's links. Usage: python short_link.py https://example.com/offer."""

import sys

from vinoc_omni import CreateShortLinkBody, VinocClient, paginate

client = VinocClient()
ac = client.company_id

link = client.short_links.short_links_create(ac=ac, create_short_link_body=CreateShortLinkBody(url=sys.argv[1]))
print(link.short_url, "->", link.url)

for item in paginate(client.short_links.short_links_list, ac=ac, limit=50, max_items=200):
    print(item.short_url, item.clicks)
