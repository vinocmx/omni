// Command buynumber lists available numbers and buys the first one.
//
//	go run ./examples/buynumber MX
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
	country := "MX"
	if len(os.Args) > 1 {
		country = os.Args[1]
	}
	ctx := context.Background()
	client, err := omni.NewClient()
	if err != nil {
		log.Fatal(err)
	}
	avail, err := omni.Result(client.API.NumbersAPI.NumbersAvailable(ctx, client.CompanyID).Country(country).Limit(5).Execute())
	if err != nil {
		log.Fatal(err)
	}
	if len(avail.Data) == 0 {
		log.Fatal("no numbers available")
	}
	n := avail.Data[0]
	fmt.Println("buying", n.E164)
	// The same Idempotency-Key is sent on every retry, so a purchase is never charged twice.
	bought, err := omni.Result(client.API.NumbersAPI.NumbersPurchase(ctx, client.CompanyID).
		PurchaseBody(*generated.NewPurchaseBody(n.E164)).Execute())
	if err != nil {
		log.Fatal(err)
	}
	fmt.Println("bought:", bought)
}
