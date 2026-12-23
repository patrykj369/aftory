# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# The application the conformance kit talks to (docs/85 §4): an executable that uses a shared library next to it.
add_library(conformance_library SHARED library.c)
set_target_properties(conformance_library PROPERTIES OUTPUT_NAME conformance)
add_library(conformance_other SHARED library.c)
target_compile_definitions(conformance_other PRIVATE ANOTHER)
add_executable(conformance-app app.c)
target_link_libraries(conformance-app PRIVATE conformance_library aftory_collector)
set_target_properties(conformance-app PROPERTIES BUILD_RPATH "$ORIGIN" BUILD_RPATH_USE_ORIGIN ON C_STANDARD 11)
