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
        need(tree.findtext('.//Version')=='0.2.4-dev1',str(p)+' version mismatch')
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
need(package['name']=='jp.takago.voiceengine' and package['version']=='0.2.4-dev1' and not package['dependencies'],'Standalone Unity package identity/dependencies')
asm=json.loads((root/'adapters/Unity/Runtime/VoiceEngine.Runtime.asmdef').read_text())
need(asm['name']=='VoiceEngine.Runtime' and not asm['references'] and set(asm['precompiledReferences'])=={'VoiceEngine.Core.dll','System.Text.Json.dll'},'Standalone Unity assembly boundary')
need('VoiceEngine.Core' in {x.get('fullname') for x in ET.parse(root/'adapters/Unity/Runtime/link.xml').iter('assembly')},'Missing core linker preservation')
print('Standalone Unity package template and assembly boundary: PASS')
