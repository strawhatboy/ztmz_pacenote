#include "transport.hpp"
#include <chrono>
#include <iostream>
#include <thread>

int main(int argc, char** argv) {
    if (argc != 2) return 2;
    ztmz::SharedScene shared;
    std::jthread worker([&](std::stop_token stop) {
        ztmz::receive(stop, shared, static_cast<unsigned short>(std::stoi(argv[1])));
    });
    bool received = false;
    for (int i = 0; i < 100; ++i) {
        std::this_thread::sleep_for(std::chrono::milliseconds(50));
        std::lock_guard lock(shared.mutex);
        if (shared.scene.layers.size() == 1 && shared.scene.layers[0].commands.size() == 1 &&
            shared.scene.layers[0].commands[0].value("text", "") == "transport fixture") {
            received = true;
            break;
        }
    }
    if (!received) {
        std::lock_guard lock(shared.mutex);
        std::cerr << "No dashboard scene received: " << shared.status << '\n';
    }
    // The server deliberately sends nothing further. Stop must cancel a blocked
    // WebSocket receive, including when Proton uses its default close timeout.
    const auto before = std::chrono::steady_clock::now();
    worker.request_stop();
    worker.join();
    const auto elapsed = std::chrono::steady_clock::now() - before;
    if (!received || elapsed > std::chrono::seconds(3)) return 1;
    std::cout << "Dashboard scene received; idle WebSocket stopped cleanly\n";
}
