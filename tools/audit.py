#!/usr/bin/env python3
from pathlib import Path
import re, xml.etree.ElementTree as ET
root=Path(__file__).resolve().parents[1]
def need(ok,msg):
    if not ok:raise SystemExit("VOICE AUDIT FAILED: "+msg)
def files(pattern):return [p for p in root.rglob(pattern) if not {'bin','obj','.git','dist'}.intersection(p.relative_to(root).parts)]
core=root/'src/VoiceEngine.Core'
for p in core.rglob('*.cs'):
    if {'bin','obj'}.intersection(p.relative_to(core).parts):continue
    need(not re.search(r'\bUnityEngine\b|\busing\s+StereoKit\b|\bMotionAI\.DotNet\.(?:Avatar|Motion|LLM|Vrm)\b',p.read_text()),str(p)+' references platform/motion')
    need(not re.search(r'\b(?:EngineSocket|MotionApiClient|PoseTiming)\b',p.read_text()),str(p)+' references MotionAI transport/pose types')
# Tests and adapters must not import MotionAI feature namespaces either.
for p in files('*.cs'):
    need(not re.search(r'\bMotionAI\.DotNet\.(?:Avatar|Motion|LLM|Vrm)\b|\b(?:EngineSocket|MotionApiClient|PoseTiming)\b',p.read_text()),str(p)+' references MotionAI feature types')
for p in files('*.csproj'):
    tree=ET.parse(p)
    for ref in tree.iter('ProjectReference'):
        target=(p.parent/ref.get('Include')).resolve()
        need(target.is_relative_to(root) and target.is_file(),str(p)+' has external/missing ProjectReference')
    if p.parent==core:
        need(not list(tree.iter('ProjectReference')),str(p)+' is not standalone')
        need(all(x.get('Include')=='System.Text.Json' for x in tree.iter('PackageReference')),str(p)+' has extra dependency')
    if 'tests' not in p.relative_to(root).parts:
        need(tree.findtext('.//Version')=='0.4.1',str(p)+' version mismatch')
solution=ET.parse(root/'VoiceEngine-DotNet.slnx')
android_solution=ET.parse(root/'VoiceEngine-Android.slnx')
desktop_projects={(root/x.get('Path')).resolve() for x in solution.iter('Project')}
android_projects={(root/x.get('Path')).resolve() for x in android_solution.iter('Project')}
need(desktop_projects|android_projects=={p.resolve() for p in files('*.csproj')},'Solution/project mismatch')
need(not any('net10.0-android' in p.read_text() for p in desktop_projects),'Android workload in desktop solution')
for p in core.rglob('*.cs'):
    if not {'bin','obj'}.intersection(p.relative_to(core).parts):need(not re.search(r'\b(?:Avalonia|PortAudio|Android\.Media)\b',p.read_text()),str(p)+' references GUI/native audio')
for name in ('AecCalibration.cs',):need(not list(root.rglob(name)),'Retired code: '+name)
print('VoiceEngine standalone project references, portable DSP, package version and solution: PASS')
import json
package=json.loads((root/'adapters/Unity/package.json').read_text())
need(package['name']=='jp.takago.voiceengine' and package['version']=='0.4.1' and not package['dependencies'],'Standalone Unity package identity/dependencies')
asm=json.loads((root/'adapters/Unity/Runtime/VoiceEngine.Runtime.asmdef').read_text())
need(asm['name']=='VoiceEngine.Runtime' and not asm['references'] and set(asm['precompiledReferences'])=={'VoiceEngine.Core.dll','System.Text.Json.dll'},'Standalone Unity assembly boundary')
need('VoiceEngine.Core' in {x.get('fullname') for x in ET.parse(root/'adapters/Unity/Runtime/link.xml').iter('assembly')},'Missing core linker preservation')
print('Standalone Unity package template and assembly boundary: PASS')

# Optional speech layer must be usable without either Android app or a UI toolkit.
speech=root/'src/VoiceEngine.Speech'
speech_project=(speech/'VoiceEngine.Speech.csproj').resolve()
speech_tree=ET.parse(speech_project)
need(speech_tree.findtext('.//TargetFramework')=='net10.0','Speech must use the portable .NET target')
need(not list(speech_tree.iter('ProjectReference')),'Speech must not reference apps or adapters')
need({x.get('Include') for x in speech_tree.iter('PackageReference')}=={'NLayer'},'Unexpected Speech dependency')
for p in speech.glob('*.cs'):
    need(not re.search(r'\b(?:Avalonia|Android|UnityEngine|StereoKit|ConversationShared|ConversationUi|ConversationAndroid|TranslationProtocol|KonnyakuTalk|LanguagePractice)\b',p.read_text()),str(p)+' references UI/platform/app types')
for p in files('*.csproj'):
    refs={(p.parent/x.get('Include')).resolve() for x in ET.parse(p).iter('ProjectReference')}
    expected=p.parent.name in {'VEApp.KonnyakuTalk','VEApp.LanguageTrainer','InterpreterSmoke'}
    need((speech_project in refs)==expected,str(p)+' unexpected Speech reference')
    if p.resolve()!=speech_project:
        need(not any(x.get('Include')=='NLayer' for x in ET.parse(p).iter('PackageReference')),str(p)+' directly references NLayer')
for name,card in [('VEApp.KonnyakuTalk','InterpreterCards'),('VEApp.LanguageTrainer','PracticeCards')]:
    p=root/'apps'/name/(card+'.cs')
    need(p.is_file() and 'BuildHistoryCard' in p.read_text(),str(p)+' missing local card UI')
for p in (root/'shared/VoiceEngine.ConversationShared').glob('*.cs'):
    need(not re.search(r'\b(?:Avalonia|Android\.Media|Android\.App)\b',p.read_text()),str(p)+' contains UI/platform code')
need('BuildHistoryCard' not in (root/'shared/VoiceEngine.ConversationUi/ConversationUi.cs').read_text(),'Shared UI contains application-specific cards')
print('Speech and sample UI dependency boundaries: PASS')

# Executables have public project names but retain their old assembly/resource identities.
app_identities = {
    'VEApp.BasicChat': ('VoiceEngine.BasicChat', 'jp.takago.voiceengine.chat', 'VE App. BasicChat'),
    'VEApp.Chat': ('VoiceEngine.Chat', 'jp.takago.voiceengine.chat.styled', 'VE App. Chat'),
    'VEApp.KonnyakuTalk': ('KonnyakuTalk', 'jp.takago.voiceengine.interpreter', 'VE App. KonnyakuTalk'),
    'VEApp.LanguageTrainer': ('VoiceEngine.LanguagePractice', 'jp.takago.voiceengine.languagepractice', 'VE App. LanguageTrainer'),
    'VEApp.Tester': ('VoiceEngine.Tester', None, None),
}
need({p.name for p in (root/'apps').iterdir() if p.is_dir()} == set(app_identities), 'Unexpected apps directory')
need({p.name for p in (root/'shared').iterdir() if p.is_dir()} == {'VoiceEngine.ConversationAndroid','VoiceEngine.ConversationShared','VoiceEngine.ConversationUi'}, 'Unexpected shared directory')
for name,(assembly,application_id,title) in app_identities.items():
    project = root/'apps'/name/(name+'.csproj')
    need(project.is_file(), name+' project name mismatch')
    tree = ET.parse(project)
    need(tree.findtext('.//AssemblyName') == assembly and tree.findtext('.//RootNamespace') == assembly, name+' assembly/resource identity changed')
    need(tree.findtext('.//ApplicationId') == application_id and tree.findtext('.//ApplicationTitle') == title, name+' app identity changed')
    need(tree.findtext('.//OutputType') == 'Exe', name+' not executable')
for p in files('*.csproj'):
    for ref in ET.parse(p).iter('Compile'):
        include=ref.get('Include')
        if include and not any(c in include for c in '*?$'):
            target=(p.parent/include).resolve()
            need(target.is_relative_to(root) and target.is_file(),str(p)+' missing linked source: '+include)
need(not list((root/'shared').rglob('*.csproj')), 'Shared sources must not become independent projects')
need((root/'apps/VEApp.Chat/Resources/raw/chat_pop.wav').is_file(), 'Chat notification resource missing')
print('VE Apps layout, assembly and Android identities, linked sources: PASS')

for p in files('*.cs'):
    need(not re.search(r'\bMotionAI\.(?:DotNet|StereoKit)\b|\bnamespace\s+MotionAI\b|\busing\s+MotionAI\s*;',p.read_text()),str(p)+' contains a legacy namespace')
    need(not re.search(r'\b(?:UChatEngine|UChatSettings|UChatSettingsConverter|UChatAudioProcessor|UChatAudioMode|UChatTool|UChatResponseSnapshot|UnityUChatAudio|StereoKitUChatAudio)\b',p.read_text(),re.IGNORECASE),str(p)+' contains a legacy type name')
print('VoiceEngine namespace migration: PASS')

# Legacy Gateway extension controls must not survive in the client UI.
# The no-op compatibility properties in the public core API are intentional.
for p in files('*.cs'):
    if p.relative_to(root).parts[0] not in {'apps','shared','adapters'}:
        continue
    need(not re.search(r'\b(?:GatewayExtensions|speech_start_ms)\b|\.Children\.Add\s*\(\s*extensions\s*\)',p.read_text()),str(p)+' references retired Gateway extension controls or wire parameters')
print('Standard Realtime client UI: PASS')
