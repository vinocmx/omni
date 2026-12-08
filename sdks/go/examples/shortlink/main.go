// Command shortlink creates a short link and lists the company's links.
//
//	go run ./examples/shortlink https://example.com/offer
package main

import (
	"context"
	"fmt"
	"log"
	"os"

	omni "github.com/vinocmx/omni/sdks/go"
	"github.com/vinocmx/omni/sdks/go/generated"
)

func main() {
	if len(os.Args) < 2 {
		log.Fatal("usage: shortlink <https url>")
	}
	ctx := context.Background()
	client, err := omni.NewClient()
	if err != nil {
		log.Fatal(err)
	}
	link, err := omni.Result(client.API.ShortLinksAPI.ShortLinksCreate(ctx, client.CompanyID).
		CreateShortLinkBody(*generated.NewCreateShortLinkBody(os.Args[1])).Execute())
	if err != nil {
		log.Fatal(err)
	}
	fmt.Println(link.ShortUrl, "->", link.Url)

	list := func(ctx context.Context, cursor string) ([]generated.ShortLink, string, error) {
		req := client.API.ShortLinksAPI.ShortLinksList(ctx, client.CompanyID).Limit(50)
		if cursor != "" {
			req = req.Cursor(cursor)
		}
		page, resp, err := req.Execute()
		if err != nil {
			return nil, "", omni.AsError(err, resp)
		}
		return page.Data, page.GetNextCursor(), nil
	}
	for item, err := range omni.Paginate(ctx, list, omni.WithMaxItems(200)) {
		if err != nil {
			log.Fatal(err)
		}
		fmt.Println(item.ShortUrl, item.Clicks)
	}
}
