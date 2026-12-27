#!/bin/sh
# Sound and picture together: mix.sh <folder with f0000.jpg ...> <output.mp4>
# The voice starts at 0.9 s. The music is cut by 0.2 s so that its beat starts with the letters.
cd "$(dirname "$0")" || exit 1
sound="$2.wav"
ffmpeg -y -hide_banner -loglevel error -i voice-1.mp3 -i music.mp3 -i buzz.mp3 -i flip.mp3 -i click.mp3 -filter_complex "
anullsrc=r=48000:cl=stereo,atrim=0:22.2,asetpts=N/SR/TB[base];
[0:a]loudnorm=I=-16:TP=-2:LRA=7,aresample=48000,aformat=channel_layouts=stereo,asetpts=N/SR/TB,adelay=900:all=1,apad=whole_dur=22.2,asplit=2[v][key];
[1:a]aresample=48000,atrim=start=0.2,asetpts=N/SR/TB,volume=-7dB,apad=whole_dur=22.2[m0];
[m0][key]sidechaincompress=threshold=0.03:ratio=5:attack=40:release=420,asetpts=N/SR/TB[m];
[2:a]aresample=48000,aformat=channel_layouts=stereo,asetpts=N/SR/TB,volume=8dB,adelay=230:all=1[b];
[3:a]aresample=48000,aformat=channel_layouts=stereo,asetpts=N/SR/TB,volume=10dB,asplit=2[f1][f2];
[f1]adelay=8250:all=1[g1];[f2]volume=-2dB,adelay=8900:all=1[g2];
[4:a]aresample=48000,aformat=channel_layouts=stereo,asetpts=N/SR/TB,volume=4dB,asplit=2[c1][c2];
[c1]adelay=13380:all=1[d1];[c2]adelay=14780:all=1[d2];
[base][v][m][b][g1][g2][d1][d2]amix=inputs=8:normalize=0:duration=first,afade=t=out:st=21.6:d=0.6[a]" -map "[a]" -t 22.2 "$sound" || exit 1
# Bring the mix to -14 LUFS with one fixed gain, peaks held under -1.5 dB.
level=$(ffmpeg -hide_banner -i "$sound" -af ebur128 -f null - 2>&1 | awk '$1 == "I:" { v = $2 } END { print v }')
gain=$(awk "BEGIN { print -14 - ($level) }")
echo "mix $level LUFS, gain $gain dB"
ffmpeg -y -hide_banner -loglevel error -framerate 30 -i "$1/f%04d.jpg" -i "$sound" \
 -af "volume=${gain}dB,alimiter=limit=0.8:level=0:attack=3:release=60" \
 -c:v libx264 -preset slow -crf 17 -pix_fmt yuv420p -vf "scale=out_color_matrix=bt709:out_range=tv" -colorspace bt709 -color_primaries bt709 -color_trc bt709 \
 -c:a aac -b:a 192k -movflags +faststart -map_metadata -1 "$2" && rm "$sound"
