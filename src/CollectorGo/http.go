// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

package collector

import (
	"bytes"
	"context"
	"crypto/tls"
	"crypto/x509"
	"encoding/json"
	"errors"
	"io"
	"net"
	"net/http"
	"strconv"
	"strings"
	"time"
	"unicode"
)

type answer struct {
	status int
	// Negative without a readable Retry-After.
	retryAfter time.Duration
	// The start of the body, at most 64 KiB.
	body []byte
}

// post sends one event: no redirects, no proxy, no cookies. The application's http.DefaultTransport and
// http.DefaultClient are not touched and have no say.
func (c *Collector) post(ctx context.Context, body []byte) (got answer, problem string, timeout bool) {
	ctx, cancel := context.WithTimeout(ctx, c.settings.RequestTimeout)
	defer cancel()
	request, err := http.NewRequestWithContext(ctx, http.MethodPost, c.settings.url, bytes.NewReader(body))
	if err != nil {
		return got, "the address is not valid", false
	}
	request.Header.Set("Content-Type", "application/json")
	request.Header.Set("Authorization", "Bearer "+c.settings.token())
	request.Header.Set("User-Agent", "aftory-collector-go/"+version)
	client := http.Client{
		// Without a Proxy function none is taken from the environment, and the token does not pass through one.
		Transport:     &http.Transport{DisableKeepAlives: true, TLSClientConfig: &tls.Config{MinVersion: tls.VersionTLS12}},
		CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse },
	}
	response, err := client.Do(request)
	if err != nil {
		return got, describe(err), errors.Is(ctx.Err(), context.DeadlineExceeded)
	}
	defer response.Body.Close()
	got = answer{status: response.StatusCode, retryAfter: -1}
	// An answer whose body is cut off or late still has its status.
	got.body, _ = io.ReadAll(io.LimitReader(response.Body, 64*1024))
	if seconds, err := strconv.ParseUint(strings.TrimSpace(response.Header.Get("Retry-After")), 10, 31); err == nil {
		got.retryAfter = time.Duration(seconds) * time.Second
	}
	return got, "", false
}

// describe says what went wrong without the address, which an error of net/http has in it.
func describe(err error) string {
	var name *net.DNSError
	var certificate *tls.CertificateVerificationError
	var authority x509.UnknownAuthorityError
	var connection *net.OpError
	switch {
	case errors.As(err, &name):
		return "its name could not be resolved"
	case errors.As(err, &certificate), errors.As(err, &authority):
		return "its certificate is not trusted"
	case errors.As(err, &connection):
		return "the connection failed"
	}
	return "the request failed"
}

// quarantined reads the receipt. Anything unreadable is a delivery like any other.
func (a answer) quarantined() (reasons string, yes bool) {
	var receipt struct {
		Validation        string
		ValidationReasons []string
	}
	if json.Unmarshal(a.body, &receipt) != nil || receipt.Validation != "quarantined" {
		return "", false
	}
	list := receipt.ValidationReasons
	reasons = strings.Map(func(r rune) rune {
		if unicode.IsPrint(r) {
			return r
		}
		return -1
	}, strings.Join(list[:min(len(list), 10)], ", "))
	return string([]rune(reasons)[:min(len([]rune(reasons)), 300)]), true
}
