#include <rewire/bridge.hpp>

#include <cassert>
#include <stdexcept>
#include <string>

namespace
{
template <typename Callback>
void ExpectInvalidArgument(Callback&& callback)
{
    try
    {
        callback();
    }
    catch (const std::invalid_argument&)
    {
        return;
    }

    throw std::runtime_error("Expected std::invalid_argument.");
}
}

int main()
{
    const rewire::bridge::LifecycleEvent event{
        "realm-\"one\"",
        "player.saved",
        42,
        1000,
        8};

    const auto request = rewire::bridge::BuildRequest(
        event,
        "rewire-native-bridge-test-api-key-0001");

    assert(request.path == "/v1/events");
    assert(request.apiKeyHeader == "X-Rewire-Api-Key");
    assert(request.contentType == "application/json");
    assert(request.body ==
        "{\"schema\":\"trinitycore.rewire.state.v1\","
        "\"nodeId\":\"realm-\\\"one\\\"\","
        "\"eventName\":\"player.saved\","
        "\"playerGuid\":42,"
        "\"timestampMs\":1000,"
        "\"shardCount\":8}");

    assert(rewire::bridge::IsSupportedEventName("player.login"));
    assert(rewire::bridge::IsSupportedEventName("player.logout"));
    assert(rewire::bridge::IsSupportedEventName("player.saved"));
    assert(!rewire::bridge::IsSupportedEventName("player.deleted"));

    ExpectInvalidArgument([] {
        rewire::bridge::BuildRequest(
            {"node-a", "player.deleted", 42, 1000, 8},
            "rewire-native-bridge-test-api-key-0001");
    });

    ExpectInvalidArgument([] {
        rewire::bridge::BuildRequest(
            {"node-a", "player.saved", 42, 1000, 8},
            "");
    });

    ExpectInvalidArgument([] {
        rewire::bridge::Serialize({"node-a", "player.saved", 0, 1000, 8});
    });

    ExpectInvalidArgument([] {
        rewire::bridge::Serialize({"node-a", "player.saved", 42, 0, 8});
    });

    ExpectInvalidArgument([] {
        rewire::bridge::Serialize({"node-a", "player.saved", 42, 1000, 0});
    });

    return 0;
}
