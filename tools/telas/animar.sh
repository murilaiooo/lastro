#!/bin/sh
# Quadros em GIF. Uso: animar.sh <pasta com quadros-<modo>/<tela>/000.png> <saída>
set -eu
mkdir -p "$2"
for d in "$1"/quadros-*/*/; do
  [ -f "$d/000.png" ] || continue
  modo=$(basename "$(dirname "$d")" | sed 's/^quadros-//'); nome=$(basename "$d"); [ "$modo" = notebook ] && nome="notebook-$nome"
  ms=$(cat "$d/ms.txt" 2>/dev/null || echo 100); fps=$(awk "BEGIN{printf \"%.3f\", 1000/$ms}")
  ffmpeg -v error -y -framerate "$fps" -i "$d/%03d.png" -vf "fps=10,scale=960:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=128:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle" -loop 0 "$2/$nome.gif"
  cp "$d/$(ls "$d" | grep png | tail -1)" "$2/$nome.png"
done
ls -l "$2" | awk '{print $5, $9}'
