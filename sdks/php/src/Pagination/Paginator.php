<?php

declare(strict_types=1);

namespace Vinoc\Omni\Pagination;

/**
 * Lazy iteration over any `{data, next_cursor}` list endpoint.
 *
 * `$call` receives the cursor (null for the first page) and returns one page: a generated model (getData()/getNextCursor()),
 * an array with data/next_cursor, or an object with those properties.
 */
final class Paginator
{
    /**
     * Yield every item of every page.
     *
     * @param callable(?string): mixed $call
     * @param array{cursor?: ?string, maxItems?: ?int, maxPages?: ?int} $options
     * @return \Generator<int, mixed>
     */
    public static function paginate(callable $call, array $options = []): \Generator
    {
        $max = $options['maxItems'] ?? null;
        $n = 0;
        if ($max !== null && $max <= 0) {
            return;
        }
        foreach (self::pages($call, $options) as $page) {
            foreach (self::items($page) as $item) {
                yield $n++ => $item;
                if ($max !== null && $n >= $max) {
                    return;
                }
            }
        }
    }

    /**
     * Yield each page as returned by `$call`; stops when next_cursor is empty or repeats.
     *
     * @param callable(?string): mixed $call
     * @param array{cursor?: ?string, maxPages?: ?int} $options
     * @return \Generator<int, mixed>
     */
    public static function pages(callable $call, array $options = []): \Generator
    {
        $cursor = $options['cursor'] ?? null;
        $maxPages = $options['maxPages'] ?? null;
        $seen = [];
        $count = 0;
        while (true) {
            $page = $call($cursor);
            yield $count++ => $page;
            $next = self::nextCursor($page);
            if ($next === null || $next === '' || isset($seen[$next]) || $next === $cursor) {
                return;
            }
            if ($maxPages !== null && $count >= $maxPages) {
                return;
            }
            $seen[$next] = true;
            $cursor = $next;
        }
    }

    /** @return array<int,mixed> */
    public static function items(mixed $page): array
    {
        $data = self::field($page, 'data');
        return is_array($data) ? array_values($data) : [];
    }

    public static function nextCursor(mixed $page): ?string
    {
        $c = self::field($page, 'next_cursor');
        return is_string($c) || is_int($c) ? (string) $c : null;
    }

    private static function field(mixed $page, string $name): mixed
    {
        if (is_array($page)) {
            return $page[$name] ?? null;
        }
        if (is_object($page)) {
            $getter = 'get' . str_replace('_', '', ucwords($name, '_'));
            if (method_exists($page, $getter)) {
                return $page->$getter();
            }
            return $page->$name ?? null;
        }
        return null;
    }
}
