#!/usr/bin/env bash
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
fonts="$root/apps/VEApp.KonnyakuTalk/Assets/Fonts"
mkdir -p "$fonts"
base='https://raw.githubusercontent.com/notofonts/noto-cjk/main/Sans'
fetch() {
  local source=$1 dest=$2 kind=$3 tmp
  if [[ -s "$dest" ]]; then
    if python3 - "$dest" "$kind" <<'PY'
import sys,pathlib
p=pathlib.Path(sys.argv[1]); b=p.read_bytes()
assert (len(b)>1000000 and b[:4] in (b'OTTO',b'\x00\x01\x00\x00')) if sys.argv[2]=='font' else b'SIL OPEN FONT LICENSE' in b.upper()
PY
    then return; fi
  fi
  tmp=$(mktemp "$fonts/.font.XXXXXX")
  if ! curl --fail --location --silent --show-error --retry 2 --connect-timeout 15 --max-time 180 "$source" -o "$tmp"; then rm -f "$tmp"; return 1; fi
  if ! python3 - "$tmp" "$kind" <<'PY'
import sys,pathlib
b=pathlib.Path(sys.argv[1]).read_bytes()
assert (len(b)>1000000 and b[:4] in (b'OTTO',b'\x00\x01\x00\x00')) if sys.argv[2]=='font' else b'SIL OPEN FONT LICENSE' in b.upper()
PY
  then rm -f "$tmp"; return 1; fi
  mv -f "$tmp" "$dest"
}
for weight in Regular Bold; do
  name="NotoSansCJKjp-$weight.otf"
  fetch "$base/OTF/Japanese/$name" "$fonts/$name" font
done
fetch "$base/LICENSE" "$fonts/LICENSE.txt" license
printf '%s\n' 'Noto Sans CJK JP fonts and OFL license ready.'
