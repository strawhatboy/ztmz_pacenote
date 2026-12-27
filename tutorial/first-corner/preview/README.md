# 试听没声音？ · Can't hear the preview?

Both WPF support clips run 21 seconds at 1920 × 1080 and 60 fps. They follow the controls on Home and end with the same spoken Mandarin preview from Serena. The English edition translates the call in its subtitles.

| Files | Use |
| --- | --- |
| zh.mp4, en.mp4 | Finished H.264 videos with narration, captions and the co-driver preview |
| zh-cover.jpg, en-cover.jpg | 1920 × 1080 covers, each showing the two playback controls |
| zh-picture.mp4, en-picture.mp4 | Silent edits with the title, menu labels, highlights and waveform |
| zh-narration.wav, en-narration.wav | Voice B narration |
| codrivers.wav | Shared Serena sample isolated on its own track |
| zh.srt, en.srt | Nine subtitle cues each, including the actual call |
| zh-voice-timing.json, en-voice-timing.json | Source files and exact narration edits |

For a native edit, position the picture, narration, co-driver audio and subtitles together at the start. Both audio tracks use 48 kHz stereo PCM and include all necessary silence. Leave their gains at unity.

## Screen sequence

| Seconds | On screen |
| --- | --- |
| 0.00–3.82 | Home, with the installed Serena voice visible. The co-driver list opens at 1.82. |
| 3.82–8.30 | Locate Playback Volume. The 0 dB button restores the original source level if the volume is muted. |
| 8.30–11.14 | Press Play Example at 10.10. This first test is intentionally silent. |
| 11.14–16.29 | Open Playback Device at 13.53 and choose the speakers or headphones in use at 15.68. |
| 16.29–17.95 | Press Play Example again at 17.61. |
| 18.00–20.26 | Serena calls 左三，过坡，不要切弯。 |
| 20.26–21.00 | Hold the result and fade out. |

## Evidence and scope

The edit uses existing localized WPF Home recordings from ch05, specifically the start and 14-begin frame sequences. The recordings show an installed voice and the 0 dB button with the volume already at 0.0 dB. The video highlights that button without staging a reset click or a muted screen. The output list was anonymized in the original recording. A note identifies the example device names onscreen. The captured build number is unavailable.

The current WPF HomePage.xaml binds the 0 dB button to ResetPlaybackGainCommand and the device list to SelectedOutputDevice. In HomePageVM.cs, ResetPlaybackGain sets PlaybackGainDb to zero. CanPlayExample requires a selected voice and non-muted gain. PlaybackGain.cs defines mute at the far-left slider position of −60 dB and unity gain at zero.

Voice B combines the two new local pickups from the voice/preview directory, the Play Example instruction from the main tutorial and the device selection instructions from ch14. The first silent test illustrates the symptom. The final call uses the three original Serena tokens from the Switch episode, combined using WPF preview timing. No gameplay, music, new screen capture or system changes were involved.

## Rebuilding and review

Run python render.py from this folder with Pillow, the original local assets and the tutorial copy of FFmpeg. Run python verify.py to check video and audio duration, frame count, subtitle count, stem isolation, decoded sound against source audio, and cover dimensions. The check and trans JPEGs are production review images.

Both videos contain 1,260 frames. Each WAV contains 1,008,000 samples per channel. Decoded audio matched the source mixes at 49.1 dB SNR for Mandarin and 48.7 dB SNR for English. Integrated loudness was −16.9 LUFS in Mandarin and −16.7 LUFS in English.
