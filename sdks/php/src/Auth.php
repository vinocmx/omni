<?php

declare(strict_types=1);

namespace Vinoc\Omni;

/** Holds the credentials; never prints or serializes them. */
final class Auth
{
    private function __construct(private readonly string $header, private readonly string $label)
    {
    }

    public static function basic(string $sid, string $secret): self
    {
        return new self('Basic ' . base64_encode($sid . ':' . $secret), 'basic(' . $sid . ':***)');
    }

    public static function bearer(string $token): self
    {
        return new self('Bearer ' . $token, 'bearer(***)');
    }

    /** The Authorization header value. */
    public function header(): string
    {
        return $this->header;
    }

    public function __toString(): string
    {
        return $this->label;
    }

    /** @return array<string,string> */
    public function __debugInfo(): array
    {
        return ['auth' => $this->label];
    }

    public function __serialize(): array
    {
        throw new \LogicException('Credentials cannot be serialized.');
    }
}
