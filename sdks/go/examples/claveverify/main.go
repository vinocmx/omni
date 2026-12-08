// Command claveverify sends an Omni Clave verification code and optionally checks it.
//
//	go run ./examples/claveverify +5215512345678 [code]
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
	if len(os.Args) < 2 {
		log.Fatal("usage: claveverify <to E.164> [code]")
	}
	ctx := context.Background()
	client, err := omni.NewClient() // VINOC_KEY_SID / VINOC_KEY_SECRET / VINOC_COMPANY_ID from the environment
	if err != nil {
		log.Fatal(err)
	}
	// The Idempotency-Key is added automatically and reused on every retry, so a retried call never sends two codes.
	body := generated.NewVerificationCreate(os.Args[1])
	body.SetCodeLength(6)
	v, err := omni.Result(client.API.OmniClaveAPI.VerificationsCreate(ctx, client.CompanyID).VerificationCreate(*body).Execute())
	if err != nil {
		log.Fatal(err)
	}
	fmt.Println("sent", v.Id, "expires", v.ExpiresAt)
	if len(os.Args) < 3 {
		return
	}
	res, err := omni.Result(client.API.OmniClaveAPI.VerificationCheck(ctx, client.CompanyID, v.Id).
		VerificationCheckBody(*generated.NewVerificationCheckBody(os.Args[2])).Execute())
	var bad *omni.BadRequestError
	if errors.As(err, &bad) {
		log.Fatalf("%s: %s", bad.Code, bad.Message)
	} else if err != nil {
		log.Fatal(err)
	}
	if res.Valid {
		fmt.Println("approved")
	} else {
		fmt.Println("wrong code,", res.AttemptsLeft, "attempts left")
	}
}
