#!/usr/bin/env python3
"""Explicit USB/ADB provisioning to the debuggable app's private directory."""
import argparse, json, subprocess, sys
from pathlib import Path
from urllib.parse import urlsplit
p=argparse.ArgumentParser()
p.add_argument('--adb',default='adb')
p.add_argument('--source',type=Path,required=True)
p.add_argument('--package',choices=('jp.takago.voiceengine.chat','jp.takago.voiceengine.chat.styled','jp.takago.voiceengine.interpreter','jp.takago.voiceengine.languagepractice'),default='jp.takago.voiceengine.chat.styled')
a=p.parse_args()
try:
    if a.source.stat().st_size>1024*1024: raise ValueError()
    data=json.loads(a.source.read_text(encoding='utf-8-sig'))
    if not isinstance(data,dict): raise ValueError()
    chat=data.get('chat',data)
    if not isinstance(chat,dict): raise ValueError()
    api=chat.get('OpenAI_RealtimeAPI_Param',chat)
    if not isinstance(api,dict): raise ValueError()
    url=urlsplit(api.get('url',''))
    if url.scheme not in ('ws','wss') or not url.hostname or not api.get('model'): raise ValueError()
    # Keep only the recognized VoiceEngine sections / legacy fields.
    keys={'OpenAI_RealtimeAPI_Param','Client_Internal_Param','url','model','apiKey','voice','instructions','vadThreshold','prefixPaddingMs','silenceDurationMs','gatewayExtensions','speechStartMs','transcriptionLanguage','transcriptionModel','aecAutoTune','aecRecordWav','aecHoldAdaptationOnDoubleTalk','aecNearEndVadEnabled','aecNearEndVadSensitivity','aecLogEvents','aecOnsetLookaheadMs','playbackBufferSeconds','aecTaps','aecMaxDelayMs','allowInsecureRemoteWs','skipTlsVerification','responseTimeoutSeconds','audioMode','halfDuplex','aecEnabled'}
    payload=(json.dumps({k:v for k,v in chat.items() if k in keys},ensure_ascii=False)+'\n').encode('utf-8')
    if len(payload)>131072: raise ValueError()
except (OSError,ValueError,TypeError,AttributeError):
    sys.exit('Invalid/missing settings or URL/model (no credentials printed).')
# No secrets in command arguments; stdin is transferred over the authorized ADB connection.
cmd="run-as "+a.package+" sh -c 'umask 077; mkdir -p files && t=$(mktemp files/.voiceengine-import.XXXXXX) && { if cat > \"$t\" && chmod 600 \"$t\" && mv -f \"$t\" files/voiceengine-import.json; then exit 0; else rm -f \"$t\"; exit 1; fi; }'"
# Stop first so the next launch reads the new settings.
try:
    subprocess.run([a.adb,'shell','am','force-stop',a.package],check=True)
    subprocess.run([a.adb,'shell','-T',cmd],input=payload,check=True)
except (OSError,subprocess.CalledProcessError):
    sys.exit('ADB provisioning failed. Check USB authorization and install the debug APK (run-as required).')
print('Private Realtime settings imported. Start the selected app on the phone.')
