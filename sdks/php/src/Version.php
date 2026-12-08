<?php

declare(strict_types=1);

namespace Vinoc\Omni;

/** SDK version: kept equal to sdks/VERSION (a unit test asserts it). */
final class Version
{
    public const SDK_VERSION = '1.3.0';

    public static function userAgent(?string $suffix = null): string
    {
        $ua = 'vinoc-omni-php/' . self::SDK_VERSION;
        if ($suffix !== null && trim($suffix) !== '') {
            $ua .= ' ' . trim($suffix);
        }
        return $ua;
    }
}
