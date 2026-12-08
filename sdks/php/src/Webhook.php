<?php

declare(strict_types=1);

namespace Vinoc\Omni;

use Vinoc\Omni\Errors\WebhookSignatureError;

/**
 * Webhook signature verification. Header `X-Vinoc-Signature: t=<unix>,v1=<hex>[,v1=<hex>...]`;
 * MAC = HMAC-SHA256(secret, "<t>.<raw body>"). Always pass the RAW request body, never a re-encoded one.
 */
final class Webhook
{
    public const HEADER = 'X-Vinoc-Signature';
    public const DEFAULT_TOLERANCE = 300;

    /**
     * @param array{tolerance?: int, now?: int} $options tolerance in seconds (default 300), now = unix seconds (tests)
     * @throws WebhookSignatureError reason malformed | expired | mismatch
     */
    public static function verify(string $secret, string $rawBody, string $header, array $options = []): void
    {
        $tolerance = (int) ($options['tolerance'] ?? self::DEFAULT_TOLERANCE);
        $now = (int) ($options['now'] ?? time());

        $t = null;
        $sigs = [];
        foreach (explode(',', $header) as $part) {
            $pair = explode('=', trim($part), 2);
            if (count($pair) !== 2) {
                throw new WebhookSignatureError('malformed', 'Malformed signature header.');
            }
            [$k, $v] = [trim($pair[0]), trim($pair[1])];
            if ($k === 't') {
                if (!preg_match('/^-?\d+$/', $v)) {
                    throw new WebhookSignatureError('malformed', 'Malformed signature timestamp.');
                }
                $t = (int) $v;
            } elseif ($k === 'v1') {
                if ($v === '' || strlen($v) % 2 !== 0 || !ctype_xdigit($v)) {
                    throw new WebhookSignatureError('malformed', 'Malformed signature value.');
                }
                $sigs[] = (string) hex2bin($v);
            }
        }
        if ($t === null || $sigs === []) {
            throw new WebhookSignatureError('malformed', 'Signature header needs t and v1.');
        }
        if (abs($now - $t) > $tolerance) {
            throw new WebhookSignatureError('expired', 'Signature timestamp is outside the tolerance.');
        }
        $expected = hash_hmac('sha256', $t . '.' . $rawBody, $secret, true);
        $ok = false;
        foreach ($sigs as $sig) {
            // No early exit: compare every candidate in constant time.
            $ok = hash_equals($expected, $sig) || $ok;
        }
        if (!$ok) {
            throw new WebhookSignatureError('mismatch', 'Signature does not match.');
        }
    }

    /** @param array{tolerance?: int, now?: int} $options */
    public static function isValid(string $secret, string $rawBody, string $header, array $options = []): bool
    {
        try {
            self::verify($secret, $rawBody, $header, $options);
            return true;
        } catch (WebhookSignatureError) {
            return false;
        }
    }

    /** Header value for a body (tests, local simulators). */
    public static function sign(string $secret, string $rawBody, ?int $t = null): string
    {
        $t ??= time();
        return 't=' . $t . ',v1=' . hash_hmac('sha256', $t . '.' . $rawBody, $secret);
    }

    /**
     * Verify, then decode the JSON event.
     *
     * @param array{tolerance?: int, now?: int} $options
     * @return array<string,mixed>
     */
    public static function constructEvent(string $secret, string $rawBody, string $header, array $options = []): array
    {
        self::verify($secret, $rawBody, $header, $options);
        $event = json_decode($rawBody, true);
        if (!is_array($event)) {
            throw new WebhookSignatureError('malformed', 'Webhook body is not a JSON object.');
        }
        return $event;
    }
}
