# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# The Aftory Collector SDK for C and C++ (PSCP-108, docs/88). Linux; needs only libcurl.
cmake_minimum_required(VERSION 3.20)
project(aftory_collector VERSION 0.1.0 LANGUAGES C)

if(NOT CMAKE_SYSTEM_NAME STREQUAL "Linux")
  message(FATAL_ERROR "The collector for C and C++ runs on Linux only so far (docs/88, section 8).")
endif()
if(NOT CMAKE_BUILD_TYPE)
  set(CMAKE_BUILD_TYPE Release)
endif()

option(BUILD_SHARED_LIBS "libaftory_collector.so instead of a static library" OFF)
option(AFTORY_COLLECTOR_TESTS "Build the tests and the conformance application" OFF)
find_package(CURL REQUIRED)
find_package(Threads REQUIRED)

add_library(aftory_collector src/collector.c src/files.c src/http.c src/process.c src/settings.c src/sha256.c src/text.c)
target_include_directories(aftory_collector PUBLIC include PRIVATE src)
target_link_libraries(aftory_collector PRIVATE CURL::libcurl Threads::Threads)
set_target_properties(aftory_collector PROPERTIES C_STANDARD 11 C_STANDARD_REQUIRED ON C_EXTENSIONS ON C_VISIBILITY_PRESET hidden POSITION_INDEPENDENT_CODE ON SOVERSION 0)
# Its thread and its exit handler live as long as the process.
target_link_options(aftory_collector PRIVATE $<$<STREQUAL:$<TARGET_PROPERTY:TYPE>,SHARED_LIBRARY>:-Wl,-z,nodelete>)

add_executable(aftory-native-manifest tools/manifest.c src/files.c src/process.c src/sha256.c src/text.c)
target_include_directories(aftory-native-manifest PRIVATE include src)
set_target_properties(aftory-native-manifest PROPERTIES C_STANDARD 11 C_STANDARD_REQUIRED ON C_EXTENSIONS ON)

add_library(Aftory::collector ALIAS aftory_collector)
include(GNUInstallDirs)
install(TARGETS aftory_collector aftory-native-manifest)
install(FILES include/aftory_collector.h DESTINATION ${CMAKE_INSTALL_INCLUDEDIR})

if(AFTORY_COLLECTOR_TESTS)
  enable_language(CXX)
  enable_testing()
  add_subdirectory(tests)
  add_subdirectory(conformance)
  foreach(target aftory_collector aftory-native-manifest)
    target_compile_options(${target} PRIVATE -Wall -Wextra -Wpedantic -Wconversion -Wshadow -Wstrict-prototypes -Werror)
  endforeach()
endif()
