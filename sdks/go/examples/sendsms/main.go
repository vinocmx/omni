// Command sendsms sends one SMS. Needs VINOC_KEY_SID, VINOC_KEY_SECRET and VINOC_COMPANY_ID.
//
//	go run ./examples/sendsms +5215522222222 "Your code is 123456"
package main

import (
	"context"
	"errors"
	"fmt"
	"log"
	"os"

	omni "github.com/vinocmx/omni/sdks/go"
	"github.com/vinocmx/omni/sdks/go/generated"
)

func main() {
	if len(os.Args) < 3 {
		log.Fatal("usage: sendsms <to E.164> <text>")
	}
	ctx := context.Background()
	client, err := omni.NewClient() // credentials from the environment
	if err != nil {
		log.Fatal(err)
	}
	body := generated.NewSendMessageBody(os.Args[2], os.Args[1])
	resp, err := client.API.MessagesAPI.MessagesSend(ctx, client.CompanyID).SendMessageBody(*body).Execute()
	if err = omni.AsError(err, resp); err != nil {
		var bal *omni.InsufficientBalanceError
		if errors.As(err, &bal) {
			log.Fatalf("top up first: %v", bal.TopUp)
		}
		log.Fatal(err)
	}
	fmt.Println("accepted:", resp.Status, "replayed:", omni.IsReplayed(resp))
}
