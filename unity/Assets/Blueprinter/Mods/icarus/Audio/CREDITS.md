# Icarus aircraft audio

Two mono 44.1 kHz PCM24 clips, the owner's picks from the audio research's aircraft pass. Runway scrape, flare release, tyre roll and skid, speed-brake airflow and canopy jettison keep the Revoker's stock clips, also by the owner's choice.

| File | Role | Length, loudness, true peak | SHA-256 |
|---|---|---|---|
| `gear_fold_icarus.wav` | Gear travel (LandingGear.foldSound, all three legs, at volume 0.379) | 4.01 s, -11.7 LUFS, -1.6 dBTP | `fff268caf7f8b5efc612577b376723f0a636e86cb146599065105d703b8ff74d` |
| `gear_latch_icarus.wav` | Gear lock (LandingGear.latchSound, at volume 0.373) | 0.85 s, -17.6 LUFS, -1.0 dBTP | `2f1751f273cb1262773bc00b50ddff845a342305aed8780a6ac301b13d7932d3` |

## Sources

All CC0 1.0 (https://creativecommons.org/publicdomain/zero/1.0/), a public-domain dedication, read from each sound's own licence link on its Freesound page. The audio used was Freesound's high-quality preview.

- "Motors_Hydraulic_Handycap_Ramp" by SoundsofTheMachine, https://freesound.org/people/SoundsofTheMachine/sounds/784981/ (gear travel, gear lock)
- "METAL SFX & FOLEY, Metal slide, clunk and clink (door bolt).wav" by Alexbuk, https://freesound.org/people/Alexbuk/sounds/391794/ (gear lock)

## How each clip was made

Gear lock is a sum of Earshot v0.4.0 renders of fits to excerpts of those recordings, so it is fresh noise and resynthesized tones, not the recordings themselves.

- **Gear travel:** the ramp recording's electric drive (excerpt at 1.04 s) over its hydraulic pump (excerpt at 7.59 s) at -3 dB, both reinforced with synthesized motor harmonics. Both layers get the same phase shift at each frequency, which spreads coincident peaks without changing their balance, then fixed gain and edge fades with no limiting. It has no lock hit of its own: every lock comes from the gear lock clip.
- **Gear lock:** the ramp motor's end-stop clunk (modal fit, 10.45 s) with a steel bolt snap 6 ms in (modal fit, 5.38 s, -7 dB). Played at 0.373, which matches the donor latch1's loudness, because the file's peak reaches -1 dBTP first.

No owner-supplied reference audio and no Nuclear Option stock audio enters any clip.

[Earshot](https://github.com/Leonxlnx/earshot) v0.4.0, copyright 2026 Leon Lin, MIT licence, was the synthesis tool; its output carries no Earshot code.
