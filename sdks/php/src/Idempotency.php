<?php

declare(strict_types=1);

namespace Vinoc\Omni;

final class Idempotency
{
    public const HEADER = 'Idempotency-Key';

    /** A UUID v4 (36 chars of [0-9a-f-]), valid as an Idempotency-Key (8-128 chars of [A-Za-z0-9-_.:]). */
    public static function newKey(): string
    {
        $b = random_bytes(16);
        $b[6] = chr((ord($b[6]) & 0x0f) | 0x40);
        $b[8] = chr((ord($b[8]) & 0x3f) | 0x80);
        $h = bin2hex($b);
        return sprintf('%s-%s-%s-%s-%s', substr($h, 0, 8), substr($h, 8, 4), substr($h, 12, 4), substr($h, 16, 4), substr($h, 20, 12));
    }
}
