// Walk the event log with the largest page size (limit is 1 to 200; 0 or a non-number answers 400 invalid_limit).
// Run: node --experimental-strip-types examples/events.ts AC123
import { VinocClient, BadRequestError, paginate } from '@vinoc/omni';

const [ac] = process.argv.slice(2);
if (!ac) throw new Error('usage: events.ts <company id>');

const client = new VinocClient();
try {
  for await (const event of paginate((cursor) => client.reports.eventsList({ ac, limit: 200, cursor }), { maxItems: 1000 })) {
    console.log(event);
  }
} catch (e) {
  if (e instanceof BadRequestError && e.code === 'invalid_limit') console.error('limit must be between 1 and 200');
  else throw e;
}
