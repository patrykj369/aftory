// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//go:build linux

package collector

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"
)

// The test program starts itself again as an application with the collector.
func TestMain(m *testing.M) {
	if mode := os.Getenv("AFTORY_TEST_APPLICATION"); mode != "" {
		application(mode)
		return
	}
	os.Exit(m.Run())
}

func application(mode string) {
	if mode == "server" {
		worker := exec.Command("/proc/self/exe")
		worker.Env = append(os.Environ(), "AFTORY_TEST_APPLICATION=worker")
		worker.Stdout = os.Stdout
		time.Sleep(1500 * time.Millisecond)
		if err := worker.Start(); err != nil {
			panic(err)
		}
		defer worker.Wait()
	}
	c := Start(options(os.Getenv("ENDPOINT")))
	for i := 0; i < 100 && c.Status().LastDeliveredAt.IsZero() && !c.Status().Standby; i++ {
		time.Sleep(50 * time.Millisecond)
	}
	fmt.Println(mode, "standby", c.Status().Standby)
	time.Sleep(time.Second)
}

func options(endpoint string) Options {
	return Options{Enabled: true, Endpoint: endpoint, InstallationExternalID: "test", NodeExternalID: "n1", Log: func(Level, string) {}}
}

// aftory answers like the real one and keeps what it was sent.
func aftory(t *testing.T, answer http.HandlerFunc) (*httptest.Server, func() []event) {
	var mutex sync.Mutex
	var events []event
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		var e event
		if err := json.NewDecoder(r.Body).Decode(&e); err != nil {
			t.Error(err)
		}
		mutex.Lock()
		events = append(events, e)
		mutex.Unlock()
		if answer != nil {
			answer(w, r)
			return
		}
		w.WriteHeader(http.StatusAccepted)
	}))
	t.Cleanup(server.Close)
	return server, func() []event {
		mutex.Lock()
		defer mutex.Unlock()
		return append([]event(nil), events...)
	}
}

func until(t *testing.T, what string, check func() bool) {
	t.Helper()
	for end := time.Now().Add(10 * time.Second); !check(); time.Sleep(10 * time.Millisecond) {
		if time.Now().After(end) {
			t.Fatalf("waited for %s", what)
		}
	}
}

func started(t *testing.T, o Options) *Collector {
	t.Helper()
	t.Setenv("TMPDIR", t.TempDir())
	if os.Getenv("AFTORY_COLLECTOR_TOKEN") == "" {
		t.Setenv("AFTORY_COLLECTOR_TOKEN", "test-token")
	}
	c := Start(o)
	t.Cleanup(c.Stop)
	return c
}

func TestWithoutADirectoryTheReleaseIsTheExecutable(t *testing.T) {
	server, events := aftory(t, nil)
	c := started(t, options(server.URL))
	until(t, "the delivery", func() bool { return !c.Status().LastDeliveredAt.IsZero() })
	executable, _ := os.Executable()
	content, err := os.ReadFile(executable)
	if err != nil {
		t.Fatal(err)
	}
	digest := sha256.Sum256(content)
	sent := events()[0]
	if len(sent.Artifacts) != 1 {
		t.Fatalf("%d artifacts", len(sent.Artifacts))
	}
	a := sent.Artifacts[0]
	if a.Name != filepath.Base(executable) || a.Digest == nil || *a.Digest != hex.EncodeToString(digest[:]) || !a.Loaded || a.Changed {
		t.Errorf("%+v", a)
	}
	if !strings.HasPrefix(sent.Runtime, "go1.") || !strings.HasSuffix(sent.Runtime, " linux/"+os.Getenv("GOARCH")) && os.Getenv("GOARCH") != "" {
		t.Errorf("runtime %q", sent.Runtime)
	}
}

func TestWorkersThatAServerStartsFromItselfReportOnce(t *testing.T) {
	server, events := aftory(t, nil)
	executable, _ := os.Executable()
	app := exec.Command(executable)
	app.Env = append(os.Environ(), "AFTORY_TEST_APPLICATION=server", "ENDPOINT="+server.URL, "AFTORY_COLLECTOR_TOKEN=test-token", "TMPDIR="+t.TempDir())
	before := time.Now()
	output, err := app.CombinedOutput()
	if err != nil {
		t.Fatal(err, string(output))
	}
	if strings.Count(string(output), "standby true") != 1 || strings.Count(string(output), "standby false") != 1 {
		t.Errorf("one of the two reports:\n%s", output)
	}
	sent := events()
	if len(sent) != 1 {
		t.Fatalf("%d events", len(sent))
	}
	start, err := time.Parse(time.RFC3339, sent[0].ProcessStartedAt)
	if err != nil || start.Sub(before).Abs() > time.Second {
		t.Errorf("the start of the server, not of its worker: %s, started after %s", sent[0].ProcessStartedAt, before)
	}
}

func TestASecondStartAndAStop(t *testing.T) {
	server, _ := aftory(t, nil)
	c := started(t, options(server.URL))
	if Start(Options{}) != c {
		t.Error("another collector while one runs")
	}
	c.Stop()
	c.Stop()
	if s := c.Status(); s.Enabled || s.DisabledReason != "not_enabled" {
		t.Errorf("%+v", s)
	}
	again := Start(options(server.URL))
	defer again.Stop()
	if again == c || !again.Status().Enabled {
		t.Error("it does not start again")
	}
}

func TestStopDoesNotWaitForAftory(t *testing.T) {
	arrived := make(chan struct{}, 1)
	release := make(chan struct{})
	server, _ := aftory(t, func(http.ResponseWriter, *http.Request) {
		arrived <- struct{}{}
		<-release
	})
	defer close(release)
	c := started(t, options(server.URL))
	<-arrived
	from := time.Now()
	c.Stop()
	if took := time.Since(from); took > time.Second {
		t.Errorf("it took %s", took)
	}
}

func TestAMistakeInTheLogFunctionDoesNotEndTheApplication(t *testing.T) {
	o := options("http://127.0.0.1:9")
	o.Log = func(Level, string) { panic("a mistake") }
	c := started(t, o)
	until(t, "the end of the collector", func() bool { return !c.Status().Enabled })
	if reason := c.Status().DisabledReason; reason != "internal_error" {
		t.Error(reason)
	}
}

func TestTheCertificateIsChecked(t *testing.T) {
	server := httptest.NewUnstartedServer(http.NotFoundHandler())
	server.Config.ErrorLog = nil
	server.StartTLS()
	defer server.Close()
	var mutex sync.Mutex
	var messages []string
	o := options(server.URL)
	o.Log = func(_ Level, message string) {
		mutex.Lock()
		defer mutex.Unlock()
		messages = append(messages, message)
	}
	c := started(t, o)
	until(t, "the refusal", func() bool { return c.Status().LastFailure == "unreachable" })
	mutex.Lock()
	defer mutex.Unlock()
	if all := strings.Join(messages, "\n"); !strings.Contains(all, "its certificate is not trusted") || strings.Contains(all, "test-token") {
		t.Error(all)
	}
}

func TestTheProxyOfTheEnvironmentIsNotUsed(t *testing.T) {
	proxied := false
	proxy := httptest.NewServer(http.HandlerFunc(func(http.ResponseWriter, *http.Request) { proxied = true }))
	defer proxy.Close()
	t.Setenv("HTTPS_PROXY", proxy.URL)
	t.Setenv("HTTP_PROXY", proxy.URL)
	c := &Collector{}
	c.settings.url, c.settings.RequestTimeout = "http://aftory.invalid/api/v1/ingest/events", 5*time.Second
	c.settings.token = func() string { return "test-token" }
	if _, problem, _ := c.post(context.Background(), []byte("{}")); problem == "" || proxied {
		t.Errorf("%q, proxied: %t", problem, proxied)
	}
}

func TestReceipts(t *testing.T) {
	long := strings.Repeat("é", 400)
	for body, expected := range map[string]string{
		`{"validation":"quarantined","validationReasons":["method_not_in_policy","x\n\u001b[31my"]}`: "method_not_in_policy, x[31my",
		`{"validation":"quarantined","validationReasons":["` + long + `"]}`:                          long[:600],
		`{"validation":"accepted","validationReasons":["no"]}`:                                       "",
		`{"validation":`: "",
		``:               "",
	} {
		reasons, quarantined := answer{body: []byte(body)}.quarantined()
		if reasons != expected || quarantined != (expected != "") {
			t.Errorf("%.60s: %q %t", body, reasons, quarantined)
		}
	}
}

func TestSettings(t *testing.T) {
	t.Setenv("AFTORY_COLLECTOR_TOKEN", "test-token")
	for address, valid := range map[string]bool{
		"https://aftory.example": true, " https://aftory.example:8443/base/ ": true, "http://localhost:1": true, "http://[::1]:1": true, "http://127.0.0.2": true,
		"http://aftory.example": false, "http://127.0.0.1.example": false, "https://user:secret@aftory.example": false, "https://aftory.example?x=1": false,
		"https://aftory.example#x": false, "https://": false, "aftory.example": false, "file:///etc/passwd": false, "https://aftory.example:99999999": true, "": false,
	} {
		var s settings
		if reason := s.read(options(address)); (reason == "") != valid {
			t.Errorf("%q: %q", address, reason)
		}
	}
	var s settings
	o := options("https://aftory.example/base/")
	if s.read(o); s.url != "https://aftory.example/base/api/v1/ingest/events" || s.origin != "https://aftory.example" {
		t.Error(s.url, s.origin)
	}
	for reason, change := range map[string]func(*Options){
		"identity_invalid":  func(o *Options) { o.InstallationExternalID = "with space" },
		"heartbeat_invalid": func(o *Options) { o.HeartbeatInterval = time.Second },
		"setting_invalid":   func(o *Options) { o.ApplicationDirectory = "/does/not/exist" },
	} {
		o := options("https://aftory.example")
		change(&o)
		if got := new(settings).read(o); got != reason {
			t.Errorf("%s: %q", reason, got)
		}
	}
	t.Setenv("AFTORY_COLLECTOR_TOKEN", "two words")
	if got := new(settings).read(options("https://aftory.example")); got != "token_missing" {
		t.Error(got)
	}
}

func TestTheTokenIsNotInWhatGoPrints(t *testing.T) {
	c := started(t, options("http://127.0.0.1:9"))
	if text := fmt.Sprintf("%v %+v", c, c.Status()); strings.Contains(text, "test-token") {
		t.Error("the token is there")
	}
}
