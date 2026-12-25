#pragma once
// Stand-ins for CNA's audio, so that the original's Sound compiles for the reference without CNA: no sound
// is ever loaded, so none of this runs.
namespace Microsoft::Xna::Framework::Audio
{
    enum class SoundState { Playing, Paused, Stopped };
}
