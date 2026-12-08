import { randomUUID } from 'node:crypto';

/** A fresh `Idempotency-Key` (UUID v4: 36 chars of `[0-9a-f-]`, inside the API's 8-128 `[A-Za-z0-9-_.:]` rule). */
export function newIdempotencyKey(): string {
  return randomUUID();
}
