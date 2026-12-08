// Command verifywebhook is an HTTP receiver that verifies Vinoc webhook signatures.
//
//	VINOC_WEBHOOK_SECRET=whsec_... go run ./examples/verifywebhook
package main

import (
	"errors"
	"fmt"
	"io"
	"log"
	"net/http"
	"os"

	omni "github.com/vinocmx/omni/sdks/go"
)

func main() {
	secret := os.Getenv("VINOC_WEBHOOK_SECRET")
	http.HandleFunc("/webhooks/vinoc", func(w http.ResponseWriter, r *http.Request) {
		// The RAW body: verifying a re-serialised JSON object never matches.
		body, err := io.ReadAll(io.LimitReader(r.Body, 1<<20))
		if err != nil {
			http.Error(w, "bad request", http.StatusBadRequest)
			return
		}
		event, err := omni.ConstructEvent(secret, body, r.Header.Get(omni.SignatureHeader))
		if err != nil {
			var sig *omni.WebhookSignatureError
			if errors.As(err, &sig) {
				log.Printf("rejected webhook: %s", sig.Reason)
				http.Error(w, "invalid signature", http.StatusBadRequest)
				return
			}
			http.Error(w, "bad request", http.StatusBadRequest)
			return
		}
		fmt.Println("message", event["message_id"], "is", event["status"])
		w.WriteHeader(http.StatusNoContent)
	})
	log.Fatal(http.ListenAndServe(":8080", nil))
}
