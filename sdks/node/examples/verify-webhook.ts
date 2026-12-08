// Verify Vinoc webhooks with node:http: read the RAW body, then Webhook.constructEvent (also fine behind Express with express.raw()).
import { createServer } from 'node:http';
import { Webhook, WebhookSignatureError, SIGNATURE_HEADER } from '@vinoc/omni';

const secret = process.env.VINOC_WEBHOOK_SECRET ?? '';

const server = createServer((req, res) => {
  const chunks: Buffer[] = [];
  req.on('data', (c: Buffer) => chunks.push(c));
  req.on('end', () => {
    const raw = Buffer.concat(chunks); // never JSON.parse before verifying
    const header = String(req.headers[SIGNATURE_HEADER.toLowerCase()] ?? '');
    try {
      const event = Webhook.constructEvent<{ status?: string; message_id?: string }>(secret, raw, header);
      console.log('event', event.message_id, event.status);
      res.writeHead(200).end('ok');
    } catch (e) {
      if (e instanceof WebhookSignatureError) {
        res.writeHead(400).end(e.reason);
      } else {
        throw e;
      }
    }
  });
});

server.listen(Number(process.env.PORT ?? 3000), () => console.log('listening'));
