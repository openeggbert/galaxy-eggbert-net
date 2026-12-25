#pragma once
#include "SoundEffectInstance.hpp"
#include <string>
namespace Microsoft::Xna::Framework::Audio
{
    class SoundEffect
    {
    public:
        struct Duration { double getTotalSecondsProperty() const { return 0.0; } };
        explicit SoundEffect(const std::string&) {}
        SoundEffectInstance CreateInstance() const { return {}; }
        Duration getDurationProperty() const { return {}; }
    };
}
