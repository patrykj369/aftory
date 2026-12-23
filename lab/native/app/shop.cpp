// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The library of the lab application: a page that went through lz4 and back.
#include <lz4.h>
#include <stdexcept>
#include <string>
#include <vector>

extern "C" const char *shop_page() {
    static std::string page;
    const std::string text = std::string("Lab app " LAB_LABEL " " LAB_VARIANT ", lz4 ") + LZ4_versionString();
    const int length = static_cast<int>(text.size());
    std::vector<char> packed(LZ4_compressBound(length));
    const int size = LZ4_compress_default(text.data(), packed.data(), length, static_cast<int>(packed.size()));
    page.assign(text.size(), '\0');
    if (size <= 0 || LZ4_decompress_safe(packed.data(), page.data(), size, length) != length) {
        throw std::runtime_error("lz4 failed");
    }
    return page.c_str();
}
