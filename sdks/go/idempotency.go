package omni

import (
	"context"
	"crypto/rand"
	"encoding/hex"
	"net/http"
)

// NewIdempotencyKey returns a random UUID v4 (36 characters), a valid Idempotency-Key for the API.
func NewIdempotencyKey() string {
	var b [16]byte
	if _, err := rand.Read(b[:]); err != nil {
		panic("omni: crypto/rand unavailable: " + err.Error())
	}
	b[6] = (b[6] & 0x0f) | 0x40
	b[8] = (b[8] & 0x3f) | 0x80
	var out [36]byte
	hex.Encode(out[0:8], b[0:4])
	out[8] = '-'
	hex.Encode(out[9:13], b[4:6])
	out[13] = '-'
	hex.Encode(out[14:18], b[6:8])
	out[18] = '-'
	hex.Encode(out[19:23], b[8:10])
	out[23] = '-'
	hex.Encode(out[24:36], b[10:16])
	return string(out[:])
}

type ctxKey int

const (
	ctxKeyIdempotency ctxKey = iota
	ctxKeyTimeout
)

// WithIdempotencyKey returns a context that makes the next call (any generated operation or Do) send this
// Idempotency-Key instead of an automatic one. The same key is reused on every retry of that call.
// Generated request builders also have their own IdempotencyKey(...) setter; an explicit header wins over the context.
func WithIdempotencyKey(ctx context.Context, key string) context.Context {
	return context.WithValue(ctx, ctxKeyIdempotency, key)
}

// IsReplayed reports whether the API answered from a stored idempotent result (header Idempotent-Replayed: true).
// Pass the *http.Response that every generated Execute() returns.
func IsReplayed(resp *http.Response) bool {
	return resp != nil && resp.Header.Get("Idempotent-Replayed") == "true"
}
