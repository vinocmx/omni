/** A page of any list endpoint: `{data, next_cursor}` (the generated models spell it `nextCursor`). */
export interface PageLike<T> {
  data?: T[] | null;
  nextCursor?: string | null;
  next_cursor?: string | null;
}

export interface PaginateOptions {
  /** Stop after this many items. */
  maxItems?: number;
  /** Start from this cursor instead of the first page. */
  cursor?: string;
}

/** Yield whole pages lazily. Stops when `next_cursor` is empty or repeats. */
export async function* paginatePages<T, P extends PageLike<T> = PageLike<T>>(
  call: (cursor: string | undefined) => Promise<P>,
  options: PaginateOptions = {},
): AsyncGenerator<P, void, undefined> {
  let cursor = options.cursor;
  const seen = new Set<string>();
  let items = 0;
  for (;;) {
    const page = await call(cursor);
    yield page;
    items += page.data?.length ?? 0;
    if (options.maxItems !== undefined && items >= options.maxItems) return;
    const next = page.nextCursor ?? page.next_cursor;
    if (!next || seen.has(next) || next === cursor) return;
    seen.add(next);
    cursor = next;
  }
}

/**
 * Iterate the items of every page of any list endpoint:
 *
 *     for await (const m of paginate((cursor) => client.messages.messagesList({ ac, limit: '100', cursor }))) { ... }
 */
export async function* paginate<T, P extends PageLike<T> = PageLike<T>>(
  call: (cursor: string | undefined) => Promise<P>,
  options: PaginateOptions = {},
): AsyncGenerator<T, void, undefined> {
  let n = 0;
  for await (const page of paginatePages<T, P>(call, options)) {
    for (const item of page.data ?? []) {
      if (options.maxItems !== undefined && n >= options.maxItems) return;
      n++;
      yield item;
    }
  }
}
