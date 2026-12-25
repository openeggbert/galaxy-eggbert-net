#pragma once
#include <bit>
#include <cstdint>
#include <cstdio>

// Floats are written as their bits: the comparison is exact.
inline unsigned B(float f) { return std::bit_cast<std::uint32_t>(f); }

struct Fnv {
    std::uint64_t h = 14695981039346656037ull;
    void add(std::uint32_t v) {
        for (int i = 0; i < 4; ++i) { h ^= (v >> (8 * i)) & 0xFF; h *= 1099511628211ull; }
    }
};
