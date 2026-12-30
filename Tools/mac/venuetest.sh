#!/bin/bash
# venuetest.sh <venue identifier or none> <song> <picture name> <seconds>: starts the game with that venue, plays the song with bots, takes a picture.
cd ~/dev/RockHero; g=http://127.0.0.1:8765
state() { curl -s -m 5 $g/state; }
curl -s -m 5 -d '' $g/quit >/dev/null; for i in $(seq 1 15); do pgrep -f RockHero.app/Contents/MacOS >/dev/null || break; sleep 1; done
/usr/bin/python3 - "$1" <<'P'
import json,sys,os
f=os.path.expanduser('~/dev/RockHero/Save/settings.json');s=json.load(open(f,encoding='utf-8-sig'))
s['PinnedVenue']={"Source":0,"Identifier":None} if sys.argv[1]=='none' else {"Source":int(os.environ.get('SRC','2')),"Identifier":sys.argv[1]}
json.dump(s,open(f,'w'),indent=2)
P
open -g -n Game/RockHero.app --args -remote-control 8765 -persistent-data-path $HOME/dev/RockHero/Save -screen-fullscreen 0 -screen-width 1280 -screen-height 720
for i in $(seq 1 40); do sleep 1; s=$(state); [[ $s == *'"Menu"'* && $s == *'"loading": false'* ]] && break; done
curl -s -d "{\"song\":\"$2\",\"players\":[{\"instrument\":\"FiveFretGuitar\",\"difficulty\":\"Expert\",\"bot\":true}]}" $g/song | head -c 300; echo
for i in $(seq 1 30); do sleep 1; [[ $(state) == *'"started": true'* ]] && break; done
sleep $4
curl -s -d "{\"name\":\"$3\"}" $g/screenshot >/dev/null; sleep 1
state | grep -vE 'yarg-assets|catalog' | tr -d '\n' | sed 's/  */ /g' | cut -c1-1800; echo
grep -hE 'etal shader|bundled shader|not support|Exception|VLC|Unity Video|Shader' ~/Library/Logs/YARC/YARG/Player.log | grep -vE 'yarg-assets|catalog|Couldn.t open' | sed 's/<[^>]*>//g' | cut -c1-230 | sort | uniq -c | sort -rn | head -14
