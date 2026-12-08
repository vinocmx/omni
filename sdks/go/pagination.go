package omni

import (
	"context"
	"iter"
	"net/http"
	"net/url"

	"github.com/vinocmx/omni/sdks/go/generated"
)

// PageOption tunes Paginate and Pages.
type PageOption func(*pageConfig)

type pageConfig struct{ maxItems int }

// WithMaxItems stops the iteration after n items (n <= 0: no limit).
func WithMaxItems(n int) PageOption { return func(p *pageConfig) { p.maxItems = n } }

// fetch performs ONE page request: cursor is "" for the first page; next is "" on the last page.
//
// Pages iterates page by page over any {data, next_cursor} list endpoint. It stops when next is empty or when the
// server repeats a cursor it already returned (never loops forever), and yields an error once, then ends.
func Pages[T any](ctx context.Context, fetch func(ctx context.Context, cursor string) (items []T, next string, err error), opts ...PageOption) iter.Seq2[[]T, error] {
	var pc pageConfig
	for _, o := range opts {
		o(&pc)
	}
	return func(yield func([]T, error) bool) {
		seen := map[string]struct{}{}
		cursor, count := "", 0
		for {
			if err := ctx.Err(); err != nil {
				yield(nil, err)
				return
			}
			items, next, err := fetch(ctx, cursor)
			if err != nil {
				yield(nil, err)
				return
			}
			if pc.maxItems > 0 && count+len(items) > pc.maxItems {
				items = items[:pc.maxItems-count]
				next = ""
			}
			count += len(items)
			if !yield(items, nil) {
				return
			}
			if next == "" || (pc.maxItems > 0 && count >= pc.maxItems) {
				return
			}
			if _, dup := seen[next]; dup || next == cursor {
				return
			}
			seen[next] = struct{}{}
			cursor = next
		}
	}
}

// Paginate yields every item of a list endpoint lazily, fetching the next page only when needed:
//
//	for item, err := range omni.Paginate(ctx, fetch) {
//		if err != nil { return err }
//		...
//	}
func Paginate[T any](ctx context.Context, fetch func(ctx context.Context, cursor string) (items []T, next string, err error), opts ...PageOption) iter.Seq2[T, error] {
	return func(yield func(T, error) bool) {
		for items, err := range Pages(ctx, fetch, opts...) {
			if err != nil {
				var zero T
				yield(zero, err)
				return
			}
			for _, it := range items {
				if !yield(it, nil) {
					return
				}
			}
		}
	}
}

// PaginateObjects iterates a generated list call that answers *generated.ObjectPage (numbers, messages, ...). fetch
// receives the cursor and must apply it with the request builder's Cursor(...). Errors are already typed.
//
//	for n, err := range omni.PaginateObjects(ctx, func(ctx context.Context, cur string) (*generated.ObjectPage, *http.Response, error) {
//		req := c.API.NumbersAPI.NumbersList(ctx, ac)
//		if cur != "" { req = req.Cursor(cur) }
//		return req.Execute()
//	}) { ... }
func PaginateObjects(ctx context.Context, fetch func(ctx context.Context, cursor string) (*generated.ObjectPage, *http.Response, error), opts ...PageOption) iter.Seq2[any, error] {
	return Paginate(ctx, func(ctx context.Context, cursor string) ([]any, string, error) {
		page, resp, err := fetch(ctx, cursor)
		if err != nil {
			return nil, "", AsError(err, resp)
		}
		if page == nil {
			return nil, "", nil
		}
		return page.Data, page.GetNextCursor(), nil
	}, opts...)
}

// PaginateRaw iterates any list endpoint through Do, for endpoints newer than the generated code. The cursor goes
// in the "cursor" query parameter; query holds the other parameters (limit, filters).
func (c *Client) PaginateRaw(ctx context.Context, path string, query url.Values, opts ...PageOption) iter.Seq2[map[string]any, error] {
	return Paginate(ctx, func(ctx context.Context, cursor string) ([]map[string]any, string, error) {
		q := url.Values{}
		for k, v := range query {
			q[k] = v
		}
		if cursor != "" {
			q.Set("cursor", cursor)
		}
		var page struct {
			Data       []map[string]any `json:"data"`
			NextCursor *string          `json:"next_cursor"`
		}
		if err := c.Do(ctx, http.MethodGet, path, &RawOptions{Query: q}, &page); err != nil {
			return nil, "", err
		}
		next := ""
		if page.NextCursor != nil {
			next = *page.NextCursor
		}
		return page.Data, next, nil
	}, opts...)
}
