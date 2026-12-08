package omni

import (
	"context"
	"errors"
	"fmt"
	"net/http"
	"net/url"
	"reflect"
	"testing"

	"github.com/vinocmx/omni/sdks/go/generated"
)

func threePages(w http.ResponseWriter, r *http.Request) {
	switch r.URL.Query().Get("cursor") {
	case "":
		writeJSON(w, 200, `{"data":[{"id":"1"},{"id":"2"}],"next_cursor":"c2"}`)
	case "c2":
		writeJSON(w, 200, `{"data":[{"id":"3"},{"id":"4"}],"next_cursor":"c3"}`)
	case "c3":
		writeJSON(w, 200, `{"data":[{"id":"5"}],"next_cursor":null}`)
	default:
		writeJSON(w, 400, `{"error":{"code":"invalid_cursor","message":"?"}}`)
	}
}

func ids(items []map[string]any) []string {
	var out []string
	for _, m := range items {
		out = append(out, m["id"].(string))
	}
	return out
}

func TestPaginateRawAcrossThreePages(t *testing.T) {
	h := newHarness(t, threePages)
	var got []map[string]any
	for it, err := range h.c.PaginateRaw(context.Background(), "/companies/"+testAC+"/numbers", url.Values{"limit": {"2"}}) {
		if err != nil {
			t.Fatal(err)
		}
		got = append(got, it)
	}
	if !reflect.DeepEqual(ids(got), []string{"1", "2", "3", "4", "5"}) || h.hits.Load() != 3 {
		t.Fatalf("ids=%v hits=%d", ids(got), h.hits.Load())
	}
}

func TestPaginateObjectsWithGeneratedCalls(t *testing.T) {
	h := newHarness(t, threePages)
	n := 0
	for _, err := range PaginateObjects(context.Background(), func(ctx context.Context, cur string) (*generated.ObjectPage, *http.Response, error) {
		req := h.c.API.NumbersAPI.NumbersList(ctx, testAC)
		if cur != "" {
			req = req.Cursor(cur)
		}
		return req.Execute()
	}) {
		if err != nil {
			t.Fatal(err)
		}
		n++
	}
	if n != 5 || h.hits.Load() != 3 {
		t.Fatalf("n=%d hits=%d", n, h.hits.Load())
	}
}

func TestPaginateObjectsTypedError(t *testing.T) {
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		writeJSON(w, 403, `{"error":{"code":"forbidden","message":"no"}}`)
	})
	for _, err := range PaginateObjects(context.Background(), func(ctx context.Context, cur string) (*generated.ObjectPage, *http.Response, error) {
		return h.c.API.NumbersAPI.NumbersList(ctx, testAC).Execute()
	}) {
		var pe *PermissionError
		if !errors.As(err, &pe) {
			t.Fatalf("err = %T %v", err, err)
		}
	}
}

func fakeFetch(pages map[string][]int, next map[string]string, calls *[]string) func(context.Context, string) ([]int, string, error) {
	return func(ctx context.Context, cur string) ([]int, string, error) {
		*calls = append(*calls, cur)
		return pages[cur], next[cur], nil
	}
}

func TestPaginateLazyAndEarlyBreak(t *testing.T) {
	var calls []string
	f := fakeFetch(map[string][]int{"": {1, 2}, "a": {3, 4}, "b": {5}}, map[string]string{"": "a", "a": "b"}, &calls)
	for v, err := range Paginate(context.Background(), f) {
		if err != nil {
			t.Fatal(err)
		}
		if v == 2 {
			break
		}
	}
	if !reflect.DeepEqual(calls, []string{""}) {
		t.Fatalf("calls = %v (must be lazy)", calls)
	}
}

func TestPaginateNeverLoopsOnRepeatedCursor(t *testing.T) {
	var calls []string
	f := fakeFetch(map[string][]int{"": {1}, "a": {2}, "b": {3}}, map[string]string{"": "a", "a": "b", "b": "a"}, &calls)
	var got []int
	for v, err := range Paginate(context.Background(), f) {
		if err != nil {
			t.Fatal(err)
		}
		got = append(got, v)
	}
	if !reflect.DeepEqual(got, []int{1, 2, 3}) || len(calls) != 3 {
		t.Fatalf("got=%v calls=%v", got, calls)
	}
	// a cursor equal to the one just used
	calls = nil
	f = fakeFetch(map[string][]int{"": {1}, "x": {2}}, map[string]string{"": "x", "x": "x"}, &calls)
	got = nil
	for v := range Paginate(context.Background(), f) {
		got = append(got, v)
	}
	if !reflect.DeepEqual(got, []int{1, 2}) {
		t.Fatalf("got=%v", got)
	}
}

func TestPaginateMaxItemsAndPages(t *testing.T) {
	var calls []string
	f := fakeFetch(map[string][]int{"": {1, 2}, "a": {3, 4}, "b": {5}}, map[string]string{"": "a", "a": "b"}, &calls)
	var got []int
	for v, err := range Paginate(context.Background(), f, WithMaxItems(3)) {
		if err != nil {
			t.Fatal(err)
		}
		got = append(got, v)
	}
	if !reflect.DeepEqual(got, []int{1, 2, 3}) || len(calls) != 2 {
		t.Fatalf("got=%v calls=%v", got, calls)
	}
	calls = nil
	var pages [][]int
	for p, err := range Pages(context.Background(), f) {
		if err != nil {
			t.Fatal(err)
		}
		pages = append(pages, p)
	}
	if !reflect.DeepEqual(pages, [][]int{{1, 2}, {3, 4}, {5}}) {
		t.Fatalf("pages = %v", pages)
	}
}

func TestPaginateErrorsAndContext(t *testing.T) {
	boom := fmt.Errorf("boom")
	n := 0
	for _, err := range Paginate(context.Background(), func(ctx context.Context, cur string) ([]int, string, error) {
		n++
		if cur == "" {
			return []int{1}, "a", nil
		}
		return nil, "", boom
	}) {
		if err != nil && !errors.Is(err, boom) {
			t.Fatal(err)
		}
	}
	ctx, cancel := context.WithCancel(context.Background())
	cancel()
	var last error
	for _, err := range Paginate(ctx, func(ctx context.Context, cur string) ([]int, string, error) { return []int{1}, "a", nil }) {
		last = err
	}
	if !errors.Is(last, context.Canceled) {
		t.Fatalf("last = %v", last)
	}
}
