#!/usr/bin/env python3
import argparse,json,subprocess,sys
from pathlib import Path
from urllib.parse import urlsplit
p=argparse.ArgumentParser();p.add_argument('--adb',default='adb');p.add_argument('--source',type=Path,required=True);p.add_argument('--package',choices=('jp.takago.voiceengine.interpreter','jp.takago.voiceengine.languagepractice'),default='jp.takago.voiceengine.interpreter');a=p.parse_args()
try:
    if a.source.stat().st_size>65536:raise ValueError()
    config=json.loads(a.source.read_text(encoding='utf-8-sig'))
    clean={}
    for lang in ('ja','en'):
        item=config[lang];clean[lang]={k:item.get(k,'') for k in ('url','model','voice','apiKey')}
        if not all(isinstance(v,str) for v in clean[lang].values()):raise ValueError()
        u=urlsplit(clean[lang]['url'])
        if u.scheme!='https' or not u.hostname or u.username or u.password or u.fragment or not clean[lang]['model'] or not clean[lang]['voice']:raise ValueError()
    data=json.dumps(clean,ensure_ascii=False).encode()
except (OSError,ValueError,KeyError,TypeError,AttributeError):sys.exit('Invalid interpreter TTS settings (credentials not printed).')
pkg=a.package
cmd="run-as "+pkg+" sh -c 'umask 077; mkdir -p files && t=$(mktemp files/.interpreter-tts.XXXXXX) && { if cat > \"$t\" && chmod 600 \"$t\" && mv -f \"$t\" files/interpreter-tts.json; then exit 0; else rm -f \"$t\"; exit 1; fi; }'"
try:
    subprocess.run([a.adb,'shell','am','force-stop',pkg],check=True)
    subprocess.run([a.adb,'shell','-T',cmd],input=data,check=True)
except (OSError,subprocess.CalledProcessError):sys.exit('ADB provisioning failed. Install the debug APK and authorize USB.')
print('Private Interpreter TTS settings imported.')
