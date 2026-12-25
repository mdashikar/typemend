# Re-recording the demo

`docs/demo.gif` and `docs/demo.mp4` are recorded on a virtual X11 desktop with a stand-in chat window, so no real conversation is shown.

* `chat.py` is a plain GTK chat window.
* `fakeai.py` answers on `127.0.0.1:11434` like Ollama, with scripted replies, so the takes are repeatable. Set Typemend's AI to Ollama and turn on live checking and predictions.
* `record.sh` starts Typemend and the chat window, types the three scenes with `xdotool` and records `raw.mp4` plus `marks.txt` (scene times) into `$OUT`.

Then add captions and make the GIF:

```bash
ffmpeg -i $OUT/raw.mp4 -vf "crop=960:720:160:70,drawtext=..." -c:v libx264 -crf 22 -pix_fmt yuv420p docs/demo.mp4
ffmpeg -i docs/demo.mp4 -vf "fps=12,scale=800:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=128:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4" docs/demo.gif
```
