// Command otpwait waits for a one-time code that arrives on one of your numbers.
//
//	go run ./examples/otpwait +5215511111111
package main

import (
	"context"
	"errors"
	"fmt"
	"log"
	"os"
	"time"

	omni "github.com/vinocmx/omni/sdks/go"
)

func main() {
	if len(os.Args) < 2 {
		log.Fatal("usage: otpwait <your number E.164>")
	}
	client, err := omni.NewClient()
	if err != nil {
		log.Fatal(err)
	}
	// ... trigger the third-party service that texts the code here, then wait for it:
	code, err := client.WaitForCode(context.Background(), client.CompanyID, os.Args[1], omni.WaitTimeout(90*time.Second))
	var timeout *omni.TimeoutError
	if errors.As(err, &timeout) {
		log.Fatal("no code arrived in time")
	}
	if err != nil {
		log.Fatal(err)
	}
	fmt.Println("code:", code)
}
