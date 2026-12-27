# Download and switch co-drivers · 下载和切换领航员

The Chinese and English edits each run 24 seconds at 1920 × 1080 and 60 frames per second. They use WPF interface recordings throughout. Both include the same two short Mandarin previews so listeners can compare the voices.

| Files | Use |
| --- | --- |
| zh.mp4, en.mp4 | Finished videos with captions, narration and previews |
| zh-picture.mp4, en-picture.mp4 | Silent picture with title, guide labels, highlights and waveforms |
| zh-narration.wav, en-narration.wav | Localized Voice B narration |
| codrivers.wav | Both co-driver previews with their original timing in the edit |
| zh.srt, en.srt | Nine caption cues per language |

For an editable draft, put the matching picture, narration, co-driver WAV and SRT at 00:00:00. The WAV tracks are stereo 48 kHz PCM with 1,152,000 samples per channel. Use unity gain.

| Seconds | Picture or sound |
| --- | --- |
| 0.250–2.506 | Serena reads 左三，过坡，不要切弯。 |
| 3.000 | Start of Voice B source, including its lead-in |
| 7.25 | Open More |
| 10.15 | Click Download for Default (微软xiaoyi) |
| 12.20 | Export indicates installation is complete. Leave it alone. |
| 15.50 | Return Home |
| 16.90–18.69 | Open the voice list and choose Default (微软xiaoyi) |
| 20.65 | Click Play Example |
| 21.250–22.865 | Xiaoyi reads the same call |
| 24.000 | End of edit |

The render uses the localized WPF frame sequences in ch05, the opening 17.6 seconds of each Voice B mix in ch11, and the original 3_left, over_crest and dont_cut voice files from Serena and downloaded Default. The two excerpts use the WPF preview settings in the clean profile. The renderer trims and blends the token boundaries before normalizing each voice. Relative timings are in tokens.json. The waveforms use the resulting audio samples.

Run python render.py from this folder to rebuild both languages with the local tutorial assets and FFmpeg.
