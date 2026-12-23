// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The header from C++, and an application that becomes a daemon's worker: app <directory> [fork|twice|off]
#include <aftory_collector.h>
#include <cstdio>
#include <cstring>
#include <string>
#ifdef _WIN32
#include <windows.h>
static void take_a_break() { Sleep(50); }
#else
#include <sys/wait.h>
#include <unistd.h>
static void take_a_break() { usleep(50000); }
#endif

static bool start(const char *directory, bool enabled, std::string &log) {
    aftory_collector_options options = AFTORY_COLLECTOR_OPTIONS_INIT;
    options.enabled = enabled;
    options.endpoint = "http://127.0.0.1:9";
    options.installation_external_id = "test";
    options.application_directory = directory;
    options.log = [](int level, const char *message, void *context) {
        *static_cast<std::string *>(context) += std::to_string(level) + " " + message + "\n";
    };
    options.log_context = &log;
    return aftory_collector_start(&options) != 0;
}

static aftory_collector_state settled() {
    aftory_collector_state state;
    for (int i = 0; i < 100; i++, take_a_break()) {
        aftory_collector_status(&state);
        if (!state.enabled || state.last_failure) break;
    }
    return state;
}

int main(int argc, char **argv) {
    static std::string log;
    const std::string mode = argc > 2 ? argv[2] : "";
    bool on = start(argv[1], mode != "off", log);
    if (mode == "twice") on = on && start("/nowhere", true, log);
    aftory_collector_state state = settled();
    std::printf("%d %s %s\n", on, state.disabled_reason ? state.disabled_reason : "-", state.last_failure ? state.last_failure : "-");
#ifndef _WIN32
    if (mode == "fork") {
        std::fflush(stdout);
        if (fork() == 0) {
            aftory_collector_status(&state);
            std::printf("child %d %s\n", state.enabled, state.disabled_reason);
            on = start(argv[1], true, log);
            state = settled();
            std::printf("child %d %s standby %d\n", on, state.last_failure ? state.last_failure : "-", state.standby);
            return 0;
        }
        wait(nullptr);
    }
#endif
    aftory_collector_stop();
    aftory_collector_status(&state);
    std::printf("stopped %d\n%s", state.enabled, log.c_str());
    return 0;
}
