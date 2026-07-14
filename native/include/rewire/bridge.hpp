#pragma once

#include <cstdint>
#include <stdexcept>
#include <string>
#include <string_view>

namespace rewire::bridge
{
inline constexpr std::string_view StateSchemaV1 = "trinitycore.rewire.state.v1";
inline constexpr std::string_view EventPath = "/v1/events";
inline constexpr std::string_view ApiKeyHeader = "X-Rewire-Api-Key";

struct LifecycleEvent
{
    std::string nodeId;
    std::string eventName;
    std::uint64_t playerGuid;
    std::uint64_t timestampMs;
    std::uint32_t shardCount;
};

struct HttpRequest
{
    std::string path;
    std::string apiKeyHeader;
    std::string apiKey;
    std::string contentType;
    std::string body;
};

inline bool IsSupportedEventName(std::string_view eventName) noexcept
{
    return eventName == "player.login" ||
        eventName == "player.logout" ||
        eventName == "player.saved";
}

inline std::string EscapeJson(std::string_view value)
{
    std::string result;
    result.reserve(value.size());

    constexpr char hex[] = "0123456789abcdef";
    for (const unsigned char character : value)
    {
        switch (character)
        {
            case '"': result += "\\\""; break;
            case '\\': result += "\\\\"; break;
            case '\b': result += "\\b"; break;
            case '\f': result += "\\f"; break;
            case '\n': result += "\\n"; break;
            case '\r': result += "\\r"; break;
            case '\t': result += "\\t"; break;
            default:
                if (character < 0x20)
                {
                    result += "\\u00";
                    result += hex[(character >> 4) & 0x0f];
                    result += hex[character & 0x0f];
                }
                else
                {
                    result += static_cast<char>(character);
                }
        }
    }

    return result;
}

inline void Validate(const LifecycleEvent& event)
{
    if (event.nodeId.empty())
    {
        throw std::invalid_argument("nodeId is required");
    }

    if (!IsSupportedEventName(event.eventName))
    {
        throw std::invalid_argument("eventName is not supported by the v1 state contract");
    }

    if (event.playerGuid == 0)
    {
        throw std::invalid_argument("playerGuid must be greater than zero");
    }

    if (event.timestampMs == 0)
    {
        throw std::invalid_argument("timestampMs must be greater than zero");
    }

    if (event.shardCount == 0)
    {
        throw std::invalid_argument("shardCount must be greater than zero");
    }
}

inline std::string Serialize(const LifecycleEvent& event)
{
    Validate(event);

    return std::string{"{\"schema\":\""} + std::string{StateSchemaV1} +
        "\",\"nodeId\":\"" + EscapeJson(event.nodeId) +
        "\",\"eventName\":\"" + EscapeJson(event.eventName) +
        "\",\"playerGuid\":" + std::to_string(event.playerGuid) +
        ",\"timestampMs\":" + std::to_string(event.timestampMs) +
        ",\"shardCount\":" + std::to_string(event.shardCount) + "}";
}

inline HttpRequest BuildRequest(const LifecycleEvent& event, std::string_view apiKey)
{
    if (apiKey.empty())
    {
        throw std::invalid_argument("apiKey is required");
    }

    return HttpRequest{
        std::string{EventPath},
        std::string{ApiKeyHeader},
        std::string{apiKey},
        "application/json",
        Serialize(event)};
}
} // namespace rewire::bridge
