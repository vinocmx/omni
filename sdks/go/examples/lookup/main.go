// Command lookup runs a portability lookup of one number.
//
//	go run ./examples/lookup +5215522222222
package main

import (
	"context"
	"fmt"
	"log"
	"os"

	omni "github.com/vinocmx/omni/sdks/go"
)

func main() {
	if len(os.Args) < 2 {
		log.Fatal("usage: lookup <number E.164>")
	}
	client, err := omni.NewClient()
	if err != nil {
		log.Fatal(err)
	}
	res, err := omni.Result(client.API.LookupsAPI.LookupsGet(context.Background(), os.Args[1]).Execute())
	if err != nil {
		log.Fatal(err)
	}
	fmt.Printf("country=%s type=%s id=%s\n", res.Country, res.GetNumberType(), res.LookupId)
}
