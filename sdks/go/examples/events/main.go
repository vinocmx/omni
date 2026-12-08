// Command events walks the event log with the largest page size. limit is 1 to 200: a larger value is clamped, and 0 or
// a non-number answers 400 invalid_limit (a *omni.BadRequestError).
//
//	go run ./examples/events
package main

import (
	"context"
	"errors"
	"fmt"
	"log"

	omni "github.com/vinocmx/omni/sdks/go"
)

func main() {
	ctx := context.Background()
	client, err := omni.NewClient()
	if err != nil {
		log.Fatal(err)
	}
	list := func(ctx context.Context, cursor string) ([]map[string]interface{}, string, error) {
		req := client.API.ReportsAPI.EventsList(ctx, client.CompanyID).Limit(200)
		if cursor != "" {
			req = req.Cursor(cursor)
		}
		page, resp, err := req.Execute()
		if err != nil {
			return nil, "", omni.AsError(err, resp)
		}
		return page.Data, page.GetNextCursor(), nil
	}
	for event, err := range omni.Paginate(ctx, list, omni.WithMaxItems(1000)) {
		var bad *omni.BadRequestError
		if errors.As(err, &bad) && bad.Code == "invalid_limit" {
			log.Fatal("limit must be between 1 and 200")
		} else if err != nil {
			log.Fatal(err)
		}
		fmt.Println(event)
	}
}
