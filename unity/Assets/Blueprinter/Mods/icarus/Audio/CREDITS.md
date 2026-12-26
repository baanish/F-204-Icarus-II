# Icarus engine audio

Seven mono 48 kHz PCM24 clips cut from one recording of an F110-GE-100 afterburning turbofan in a hush house, standing in for the J79: it is not J79 audio. The Icarus is built as a turbojet, so the exhaust carries the sound and the whine sits under it. The Revoker's turbine intake and turbine air layers stay stock, outside and in the cockpit, as do the airflow and distant layers.

| File | Role | SHA-256 |
|---|---|---|
| `engine_turbine_f110.wav` | Turbine whine outside (Turbojet spool source, alone on turbine_spool_audio, level set by SpoolGain) | `85c36614f26954db57038f7d815ad6a176000b56f3d3e38e5ca326b35cf09234` |
| `engine_turbine_cockpit_f110.wav` | Turbine whine in the cockpit (the spool source's cockpit clip) | `59ce1118e3e4b48455f51fe4320e26aed52e36a7def423c6f07793c898f27834` |
| `engine_exhaust_low_f110.wav` | Low-power exhaust (Aircraft exhaustAirMinAudio, alone on exhaust_low_audio, plus 10 dB at idle easing to none by mid thrust from ExhaustLowGain) | `635095caebf15ced00b6f664fffc4983c8ff83720a6e9afeae4dd814842f3825` |
| `engine_exhaust_high_f110.wav` | High-power exhaust (Aircraft exhaustAirMaxAudio, alone on exhaust_high_audio, plus 5 dB from SourceGain) | `c145be2231545d7a6a8c630240cb866b34050633846654d1b7ee5e19c2b7bfc1` |
| `engine_reheat_f110.wav` | Reheat outside (the afterburner's near source, alone on afterburner_audio, trimmed and eased in by ReheatAudio) | `6eadb9ad7fc3ba438eba24e7de1010f6686ac63a2accf6a31aae76fe9a761575` |
| `engine_reheat_cockpit_f110.wav` | Reheat in the cockpit (the afterburner's cockpit clip, same source) | `0200ac561296a1455b0f8c966e3a4604c70d993a29023eff83c7fa0b99f9ae83` |
| `engine_reheat_light_f110.wav` | Afterburner light-up, played once per light (afterburner_light, plus 6 dB from SourceGain) | `97d179e00a586f02e71f6928bca7eeaebbe881a55b1d17c1d5004000f8f7f34c` |

## Source

"177th Fighter Wing gas turbine engine testing" by USAF / New Jersey Air National Guard, Master Sgt. Andrew Moseley, VIRIN 170131-Z-YH452-001, 31 January 2017, https://www.dvidshub.net/video/512154/177th-fighter-wing-gas-turbine-engine-testing . Public domain per the DVIDS item and https://www.dvidshub.net/about/copyright . The appearance of U.S. Department of War (DoW) visual information does not imply or constitute DoW endorsement.

## How each clip was made

[`tools/engine_loops.py`](https://github.com/baanish/F-204-Icarus-II/blob/main/tools/engine_loops.py) cuts every clip from the video's audio track (48 kHz) with fixed sections, filters and linear gain, and its comments give each setting. Each loop is crossfaded at its seam over 0.5 s.

- **Turbine:** the dry hold at 71.5-80.5 s, the steadiest stretch of the recording (the 1,793 Hz fan line moves under 0.7 dB), high-passed at 450 Hz, each frequency's level held steady over 0.4 s so no line swells, its upper mids raised 2 dB, and slowed so the fan line plays at 636 Hz at idle and 1,220 Hz at full rpm under the game's own spool pitch. The cockpit cut rolls off above 1.2 kHz.
- **Exhaust low:** the dry hold at 225-234.7 s with its engine-order lines removed in the STFT and each frequency held steady over 1.5 s, two leftover lines at 135 and 176 Hz eased 3 dB, its 60-250 Hz raised and its top rolled off.
- **Exhaust high:** the reheat hold at 285-291.6 s, equalised to an open-air exhaust: 60-250 Hz raised, falling off above 3 kHz.
- **Reheat:** the reheat hold at 292-303 s, equalised the same way. The cockpit cut drops the sub-bass and keeps 120 Hz to 1 kHz.
- **Reheat light:** 0.8 s of the reheat hold at 303.2 s under a fast-attack envelope, with a low thump and a short crack from the same audio.

No Nuclear Option stock audio enters any clip.

## Aircraft sounds

Two mono 44.1 kHz PCM24 clips, the owner's picks from the audio research's aircraft pass. Runway scrape, flare release, tyre roll and skid, speed-brake airflow and canopy jettison keep the Revoker's stock clips, also by the owner's choice.

| File | Role | Length, loudness, true peak | SHA-256 |
|---|---|---|---|
| `gear_fold_icarus.wav` | Gear travel (LandingGear.foldSound, all three legs, at volume 0.379) | 4.01 s, -11.7 LUFS, -1.6 dBTP | `fff268caf7f8b5efc612577b376723f0a636e86cb146599065105d703b8ff74d` |
| `gear_latch_icarus.wav` | Gear lock (LandingGear.latchSound, at volume 0.373) | 0.85 s, -17.6 LUFS, -1.0 dBTP | `2f1751f273cb1262773bc00b50ddff845a342305aed8780a6ac301b13d7932d3` |

### Sources

All CC0 1.0 (https://creativecommons.org/publicdomain/zero/1.0/), a public-domain dedication, read from each sound's own licence link on its Freesound page. The audio used was Freesound's high-quality preview.

- "Motors_Hydraulic_Handycap_Ramp" by SoundsofTheMachine, https://freesound.org/people/SoundsofTheMachine/sounds/784981/ (gear travel, gear lock)
- "METAL SFX & FOLEY, Metal slide, clunk and clink (door bolt).wav" by Alexbuk, https://freesound.org/people/Alexbuk/sounds/391794/ (gear lock)

### How each clip was made

Gear lock is a sum of Earshot v0.4.0 renders of fits to excerpts of those recordings, so it is fresh noise and resynthesized tones, not the recordings themselves.

- **Gear travel:** the ramp recording's electric drive (excerpt at 1.04 s) over its hydraulic pump (excerpt at 7.59 s) at -3 dB, both reinforced with synthesized motor harmonics. Both layers get the same phase shift at each frequency, which spreads coincident peaks without changing their balance, then fixed gain and edge fades with no limiting. It has no lock hit of its own: every lock comes from the gear lock clip.
- **Gear lock:** the ramp motor's end-stop clunk (modal fit, 10.45 s) with a steel bolt snap 6 ms in (modal fit, 5.38 s, -7 dB). Played at 0.373, which matches the donor latch1's loudness, because the file's peak reaches -1 dBTP first.

No owner-supplied reference audio and no Nuclear Option stock audio enters any clip.

[Earshot](https://github.com/Leonxlnx/earshot) v0.4.0, copyright 2026 Leon Lin, MIT licence, was the synthesis tool; its output carries no Earshot code.
