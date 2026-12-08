"""Walk the event log with the largest page size (limit is 1 to 200; 0 or a non-number answers 400 invalid_limit)."""

from vinoc_omni import BadRequestError, VinocClient, paginate

client = VinocClient()
try:
    for event in paginate(client.reports.events_list, ac=client.company_id, limit=200, max_items=1000):
        print(event)
except BadRequestError as e:
    if e.code != "invalid_limit":
        raise
    print("limit must be between 1 and 200")
