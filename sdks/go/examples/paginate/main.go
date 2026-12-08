// Command paginate walks every number of the company, across pages.
//
//	go run ./examples/paginate
package main

import (
	"context"
	"fmt"
	"log"
	"net/http"

	omni "github.com/vinocmx/omni/sdks/go"
	"github.com/vinocmx/omni/sdks/go/generated"
)

func main() {
	ctx := context.Background()
	client, err := omni.NewClient()
	if err != nil {
		log.Fatal(err)
	}
	list := func(ctx context.Context, cursor string) (*generated.ObjectPage, *http.Response, error) {
		req := client.API.NumbersAPI.NumbersList(ctx, client.CompanyID).Limit(50)
		if cursor != "" {
			req = req.Cursor(cursor)
		}
		return req.Execute()
	}
	count := 0
	for item, err := range omni.PaginateObjects(ctx, list, omni.WithMaxItems(1000)) {
		if err != nil {
			log.Fatal(err)
		}
		count++
		fmt.Println(item)
	}
	fmt.Println("total:", count)
}
