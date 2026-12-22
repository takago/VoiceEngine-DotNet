#!/usr/bin/env python3
"""Copy only the VoiceEngine chat settings and TTS config; never replace a local file."""
import argparse, json, os
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument('--source',type=Path,default=Path.home()/'Downloads');p.add_argument('--dest',type=Path,default=Path(__file__).resolve().parents[1]);args=p.parse_args()
args.dest.mkdir(parents=True,exist_ok=True)
def copy(name,target,chat=False):
    src=args.source/name; dst=args.dest/target
    if dst.exists() or dst.is_symlink(): print(f'{target}: existing file preserved');return
    if not src.is_file():print(f'{name}: missing; configure {target} manually');return
    try:
        with src.open(encoding='utf-8-sig') as f: data=json.load(f)
        if not isinstance(data,dict):raise ValueError()
        if chat:
            if 'chat' in data:data=data['chat']
            if not isinstance(data,dict) or not any(k in data for k in ('OpenAI_RealtimeAPI_Param','Client_Internal_Param','url')):raise ValueError()
        payload=(json.dumps(data,ensure_ascii=False,indent=2)+'\n').encode('utf-8')
    except (OSError,ValueError,TypeError):raise SystemExit(f'{name}: invalid or unreadable JSON (contents not printed)')
    try:
        fd=os.open(dst,os.O_WRONLY|os.O_CREAT|os.O_EXCL,0o600)
    except FileExistsError:print(f'{target}: existing file preserved');return
    with os.fdopen(fd,'wb') as f:f.write(payload)
    print(f'{target}: imported privately (no key output)')
copy('MotionAI-settings.json','settings.json',True);copy('audio-setup-tts.json','audio-setup-tts.json')
