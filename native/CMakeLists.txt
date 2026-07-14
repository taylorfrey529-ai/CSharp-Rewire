cmake_minimum_required(VERSION 3.20)
project(RewireNativeBridge LANGUAGES CXX)

add_library(rewire_bridge INTERFACE)
target_include_directories(
    rewire_bridge
    INTERFACE
        ${CMAKE_CURRENT_SOURCE_DIR}/include)
target_compile_features(rewire_bridge INTERFACE cxx_std_20)

add_executable(rewire_bridge_tests tests/bridge_tests.cpp)
target_link_libraries(rewire_bridge_tests PRIVATE rewire_bridge)

if(MSVC)
    target_compile_options(rewire_bridge_tests PRIVATE /W4 /WX /permissive-)
else()
    target_compile_options(rewire_bridge_tests PRIVATE -Wall -Wextra -Wpedantic -Werror)
endif()

enable_testing()
add_test(NAME rewire_bridge_contract COMMAND rewire_bridge_tests)
