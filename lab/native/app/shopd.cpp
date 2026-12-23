// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The C++ lab application (PSCP-108): a server that forks three workers. Each worker loads the shop library and starts the
// collector. SIGHUP replaces the workers and keeps the server.
#include <aftory_collector.h>
#include <arpa/inet.h>
#include <csignal>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <dlfcn.h>
#include <filesystem>
#include <string>
#include <sys/socket.h>
#include <sys/wait.h>
#include <unistd.h>
#include <vector>

#ifdef LAB_STATIC
extern "C" const char *shop_page();
#endif

namespace {

volatile sig_atomic_t reload = 0;

using page_function = const char *(*)();

page_function load_shop(const std::filesystem::path &root) {
#ifdef LAB_STATIC
    (void)root;
    return shop_page;
#else
    void *library = dlopen((root / "lib/libshop.so").c_str(), RTLD_NOW);
    if (!library) {
        std::fprintf(stderr, "%s\n", dlerror());
        std::exit(1);
    }
    return reinterpret_cast<page_function>(dlsym(library, "shop_page"));
#endif
}

[[noreturn]] void work(int listener, const std::filesystem::path &root) {
    std::signal(SIGHUP, SIG_DFL);
    const page_function page = load_shop(root);
    aftory_collector_options options = AFTORY_COLLECTOR_OPTIONS_INIT;
    options.enabled = 1;
    options.endpoint = std::getenv("LAB_AFTORY");
    options.installation_external_id = std::getenv("LAB_INSTALLATION_ID");
    options.node_external_id = std::getenv("LAB_NODE_ID");
    options.application_directory = root.c_str();
    options.heartbeat_interval = 10;
    aftory_collector_start(&options);
    for (;;) {
        const int client = accept(listener, nullptr, nullptr);
        if (client < 0) continue;
        char request[4096];
        if (read(client, request, sizeof request) > 0) {
            const std::string body = std::string(page()) + ", process " + std::to_string(getpid()) + "\n";
            const std::string answer = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nConnection: close\r\nContent-Length: " + std::to_string(body.size()) + "\r\n\r\n" + body;
            if (send(client, answer.data(), answer.size(), MSG_NOSIGNAL) < 0) std::perror("send");
        }
        close(client);
    }
}

pid_t start_worker(int listener, const std::filesystem::path &root) {
    const pid_t child = fork();
    if (child == 0) work(listener, root);
    return child;
}

}  // namespace

int main() {
    const auto root = std::filesystem::read_symlink("/proc/self/exe").parent_path().parent_path();
    const int listener = socket(AF_INET, SOCK_STREAM | SOCK_CLOEXEC, 0), on = 1;
    sockaddr_in address{};
    address.sin_family = AF_INET;
    address.sin_port = htons(static_cast<uint16_t>(std::atoi(std::getenv("LAB_PORT"))));
    address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    setsockopt(listener, SOL_SOCKET, SO_REUSEADDR, &on, sizeof on);
    if (bind(listener, reinterpret_cast<sockaddr *>(&address), sizeof address) != 0 || listen(listener, 16) != 0) {
        std::perror("listen");
        return 1;
    }
    struct sigaction action{};
    action.sa_handler = [](int) { reload = 1; };
    sigaction(SIGHUP, &action, nullptr);
    std::vector<pid_t> workers;
    for (int i = 0; i < 3; i++) workers.push_back(start_worker(listener, root));
    for (;;) {
        // Ends early when SIGHUP comes.
        if (!reload && waitpid(-1, nullptr, 0) > 0) return 1;
        if (!reload) continue;
        reload = 0;
        for (pid_t &worker : workers) {
            kill(worker, SIGTERM);
            waitpid(worker, nullptr, 0);
            worker = start_worker(listener, root);
        }
    }
}
