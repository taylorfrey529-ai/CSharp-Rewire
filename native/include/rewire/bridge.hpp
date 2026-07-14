#pragma once

#include <array>
#include <cstdint>
#include <iomanip>
#include <sstream>
#include <stdexcept>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

namespace rewire::bridge
{
inline constexpr std::string_view StateSchemaV1 = "trinitycore.rewire.state.v1";
inline constexpr std::string_view EventPath = "/v1/events";
inline constexpr std::string_view ApiKeyHeader = "X-Rewire-