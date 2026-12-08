<?php

declare(strict_types=1);

namespace Vinoc\Omni;

use Vinoc\Omni\Errors\VinocTimeoutError;

/**
 * OTP long poll over `GET /companies/{ac}/numbers/{pn}/messages:wait` (hand-written on VinocClient::raw()).
 * Raises VinocTimeoutError when the overall timeout elapses without a (matching) message.
 */
final class NumbersWait
{
    /**
     * @param array{since?: ?string, timeout?: int|float, pollTimeout?: int, match?: callable|string|null, clock?: callable} $options
     *        since: MO id or RFC 3339; timeout: overall seconds (120); pollTimeout: per request seconds (25);
     *        match: predicate(array $message): bool, or a regex tested on the body; clock: callable returning seconds (tests).
     * @return array<string,mixed> the decoded InboundMessage
     */
    public static function waitForMessage(VinocClient $client, string $ac, string $pn, array $options = []): array
    {
        $since = $options['since'] ?? null;
        $timeout = (float) ($options['timeout'] ?? 120);
        $pollTimeout = max(1, min(30, (int) ($options['pollTimeout'] ?? 25)));
        $matcher = self::matcher($options['match'] ?? null);
        $clock = $options['clock'] ?? static fn (): float => microtime(true);
        $start = $clock();
        $path = 'companies/' . rawurlencode($ac) . '/numbers/' . rawurlencode($pn) . '/messages:wait';

        while (true) {
            $remaining = $timeout - ($clock() - $start);
            if ($remaining <= 0) {
                throw new VinocTimeoutError('No matching inbound message within ' . $timeout . ' seconds.');
            }
            $ask = max(1, min($pollTimeout, (int) ceil($remaining)));
            $res = $client->raw('GET', $path, [
                'query' => ['since' => $since, 'timeout' => $ask],
                'timeout' => $pollTimeout + 10,
            ]);
            $msg = is_array($res) ? ($res['data'] ?? null) : null;
            if (!is_array($msg) || !empty($res['timed_out'])) {
                continue;
            }
            if ($matcher === null || $matcher($msg)) {
                return $msg;
            }
            $id = $msg['id'] ?? $msg['message_id'] ?? null;
            if (is_string($id) && $id !== '') {
                $since = $id;
            }
        }
    }

    /**
     * First `otp_candidates` entry, else the first match of `pattern` (default \d{4,8}) in the body.
     *
     * @param array{since?: ?string, timeout?: int|float, pollTimeout?: int, pattern?: string, clock?: callable} $options
     */
    public static function waitForCode(VinocClient $client, string $ac, string $pn, array $options = []): string
    {
        $regex = self::regex($options['pattern'] ?? '\d{4,8}');
        $extract = static function (array $m) use ($regex): ?string {
            $c = $m['otp_candidates'] ?? null;
            if (is_array($c) && $c !== [] && (is_string(reset($c)) || is_int(reset($c)))) {
                return (string) reset($c);
            }
            if (is_string($m['body'] ?? null) && preg_match($regex, $m['body'], $mm) === 1) {
                return $mm[0];
            }
            return null;
        };
        $options['match'] = static fn (array $m): bool => $extract($m) !== null;
        unset($options['pattern']);
        $msg = self::waitForMessage($client, $ac, $pn, $options);
        return (string) $extract($msg);
    }

    private static function matcher(callable|string|null $match): ?callable
    {
        if ($match === null) {
            return null;
        }
        if (is_string($match)) {
            $regex = self::regex($match);
            return static fn (array $m): bool => is_string($m['body'] ?? null) && preg_match($regex, $m['body']) === 1;
        }
        return static fn (array $m): bool => (bool) $match($m);
    }

    private static function regex(string $p): string
    {
        return $p !== '' && in_array($p[0], ['/', '~', '#', '%'], true) ? $p : '~' . str_replace('~', '\~', $p) . '~u';
    }
}
