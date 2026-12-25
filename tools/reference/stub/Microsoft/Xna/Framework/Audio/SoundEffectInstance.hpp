#pragma once
#include "SoundState.hpp"
namespace Microsoft::Xna::Framework::Audio
{
    class SoundEffectInstance
    {
    public:
        SoundState getStateProperty() const { return SoundState::Stopped; }
        void setIsLoopedProperty(bool) {}
        void setVolumeProperty(float) {}
        void setPitchProperty(float) {}
        void Play() {}
        void Stop() {}
    };
}
