#!/bin/bash
# Records docs/demo raw footage on an X11 display (a 1280x800 Xvfb works well).
# Needs: xdotool, ffmpeg, python3 with GTK 3, a Release build of src/Typemend.Desktop,
# LanguageTool running, and fakeai.py running (python3 fakeai.py) with Typemend set to Ollama.
HERE="$(cd "$(dirname "$0")" && pwd)"; OUT="$OUT"; mkdir -p "$OUT"
pkill -f demo/chat.py; pkill -f Typemend.dll; sleep 0.5
(cd "$HERE/../.." && nohup dotnet src/Typemend.Desktop/bin/Release/net8.0/Typemend.dll > $OUT/app.log 2>&1 &)
sleep 6
(python3 "$HERE/chat.py" > $OUT/chat.log 2>&1 &)
sleep 2.5
W=$(xdotool search --onlyvisible --name Chat | head -1); xdotool windowactivate --sync $W
xdotool mousemove 640 690 click 1; sleep 0.5
rm -f $OUT/raw.mp4 $OUT/marks.txt
ffmpeg -loglevel error -f x11grab -framerate 20 -video_size 1280x800 -i "$DISPLAY" -c:v libx264 -preset ultrafast -crf 18 $OUT/raw.mp4 &
FF=$!
T0=$(date +%s.%N); sleep 0.8
mark() { echo "$1 $(echo "$(date +%s.%N) - $T0" | bc)" >> $OUT/marks.txt; }
mark s1
xdotool type --delay 55 "hey, sorry i was late becuase of the trafic"; sleep 3.2
mark tab1; xdotool key Tab; sleep 1.8; xdotool key Return; sleep 1
mark s2
xdotool type --delay 60 "Can you send me the"; sleep 3.0
mark tab2; xdotool key Tab; sleep 1.8; xdotool key Return; sleep 1
mark s3
xdotool type --delay 55 "i dont think we can make it tomorow"; sleep 0.6
mark key3; xdotool key ctrl+alt+g; sleep 3.2
mark rw; xdotool mousemove --sync 929 633; sleep 0.4; xdotool click 1; sleep 0.9
xdotool mousemove --sync 978 678; sleep 0.4; xdotool click 1; sleep 2.6
mark rep; xdotool mousemove --sync 1069 633; sleep 0.5; xdotool click 1; sleep 1.4
xdotool mousemove 640 600; xdotool key Return; sleep 2.5
mark end
kill -INT $FF; wait $FF 2>/dev/null
