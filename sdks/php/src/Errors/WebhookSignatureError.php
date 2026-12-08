<?php

declare(strict_types=1);

namespace Vinoc\Omni\Errors;

/** A webhook signature failed verification. `reason` is malformed | expired | mismatch. */
class WebhookSignatureError extends VinocError
{
    public function __construct(public readonly string $reason, string $message = '')
    {
        parent::__construct($message !== '' ? $message : 'Invalid webhook signature (' . $reason . ').');
    }
}
