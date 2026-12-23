#!/usr/bin/env python3
"""Build a standalone UPM from the same portable runtime closure used by MotionAI."""
import hashlib,json,os,shutil,subprocess,sys,tarfile,tempfile,re
from pathlib import Path
from unity_distribution import need,write,resolve_runtime_assets,stage_runtime_notices
ROOT=Path(__file__).resolve().parents[1]
DIST=ROOT/'dist'
PROJECT=ROOT/'src/VoiceEngine.Core/VoiceEngine.Core.csproj'
DOTNET=Path(os.environ.get('DOTNET_ROOT',str(Path.home()/'.dotnet'))).expanduser()/'dotnet'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def meta(p,package):
    path=p.with_name(p.name+'.meta')
    if path.exists():return
    guid=hashlib.md5(('TAKAGO LAB/VoiceEngine-Unity/'+p.relative_to(package).as_posix()).encode()).hexdigest()
    if p.is_dir():kind='folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n'
    elif p.suffix=='.dll':kind='''PluginImporter:
  externalObjects: {}
  serializedVersion: 2
  iconMap: {}
  executionOrder: {}
  defineConstraints: []
  isPreloaded: 0
  isOverridable: 0
  isExplicitlyReferenced: 0
  validateReferences: 1
  platformData:
  - first:
      Any:
    second:
      enabled: 1
      settings: {}
'''
    elif p.suffix=='.asmdef':kind='AssemblyDefinitionImporter:\n  externalObjects: {}\n'
    elif p.suffix in ('.json','.md','.txt','.xml') or p.name=='LICENSE':kind='TextScriptImporter:\n  externalObjects: {}\n'
    else:kind='DefaultImporter:\n  externalObjects: {}\n'
    write(path,'fileFormatVersion: 2\nguid: '+guid+'\n'+kind+'  userData: \n  assetBundleName: \n  assetBundleVariant: \n')
def validate(package):
    manifest=json.loads((package/'Runtime/Plugins/VoiceEngine/manifest.json').read_text())
    info=json.loads((package/'package.json').read_text())
    need(info['name']=='jp.takago.voiceengine' and info['version']=='0.2.4-dev1','Invalid UPM identity')
    plugins=package/'Runtime/Plugins/VoiceEngine'
    need(set(manifest['dlls'])=={p.name for p in plugins.glob('*.dll')},'DLL manifest mismatch')
    need('VoiceEngine.Core.dll' in manifest['dlls'] and 'System.Text.Json.dll' in manifest['dlls'],'Missing core/JSON runtime')
    need(not any(n.startswith('MotionAI.') or n.startswith('StereoKit') for n in manifest['dlls']),'Unexpected platform/MotionAI DLL')
    for name,digest in manifest['dlls'].items():need(sha(plugins/name)==digest,'DLL hash mismatch: '+name)
    for source in (ROOT/'adapters/Unity/Runtime/UChat').iterdir():
        need(sha(package/'Runtime/UChat'/source.name)==sha(source),'Audio adapter mismatch: '+source.name)
    need(sha(package/'LICENSE')==sha(ROOT/'LICENSE'),'License mismatch')
    for dependency in set(manifest['sources'].values())-{'project'}:
        d=package/'ThirdPartyNotices~'/dependency.replace('/','-')
        need((d/'license-provenance.json').is_file() and any(p.is_file() and p.stat().st_size for p in d.rglob('*') if p.name.lower().startswith('license') and p.name!='license-provenance.json'),'Missing dependency license: '+dependency)
    guids=set()
    for p in package.rglob('*'):
        parts=p.relative_to(package).parts
        need(p.name not in {'settings.json','audio-setup-tts.json','.env','avatar.json'} and p.suffix.lower() not in {'.wav','.pcm','.mp3','.vrm','.vrma'},'Private or unrelated asset: '+str(p))
        if any(x.startswith('.') or x.endswith('~') for x in parts):continue
        if p.suffix=='.meta':
            match=re.search(r'^guid: ([a-f0-9]{32})$',p.read_text(),re.M)
            need(match and match[1] not in guids,'Invalid/duplicate GUID: '+str(p));guids.add(match[1])
        else:need(p.with_name(p.name+'.meta').is_file(),'Missing meta: '+str(p))
    asm=json.loads((package/'Runtime/VoiceEngine.Runtime.asmdef').read_text())
    need(set(asm['precompiledReferences'])<=set(manifest['dlls']),'Unresolved asmdef reference')
    print('Standalone UPM identity, runtime closure, adapter hashes, licenses, GUIDs and privacy: PASS')
def stage(package,output,assets,commit):
    package.mkdir()
    source=ROOT/'adapters/Unity'
    shutil.copy2(source/'package.json',package/'package.json')
    shutil.copytree(source/'Runtime',package/'Runtime')
    shutil.copy2(ROOT/'LICENSE',package/'LICENSE')
    shutil.copy2(ROOT/'CHANGELOG.md',package/'CHANGELOG.md')
    write(package/'README.md','''# VoiceEngine-DotNet for Unity\n\nUI-independent audio adapter and managed Realtime engine. See Documentation~/QUICKSTART.md. Do not install together with MotionAI's embedded VoiceEngine UPM. Double talk is experimental; IL2CPP/Quest require testing.\n''')
    documentation=package/'Documentation~';documentation.mkdir()
    for n in ('QUICKSTART.md','QUICKSTART.ja.md','AEC.md','AEC.ja.md','UCHAT.md'):shutil.copy2(ROOT/'docs'/n,documentation/n)
    runtime,dlls=resolve_runtime_assets(assets,output,'VoiceEngine.Core.dll')
    plugins=package/'Runtime/Plugins/VoiceEngine';plugins.mkdir(parents=True)
    for p in dlls:shutil.copy2(p,plugins/p.name)
    manifest={'voiceengine_commit':commit,'target':'netstandard2.1','dlls':{p.name:sha(plugins/p.name) for p in dlls},'sources':runtime,'status':'Development; Unity compile and AOT verification required'}
    write(plugins/'manifest.json',json.dumps(manifest,indent=2)+'\n')
    stage_runtime_notices(manifest,assets,package/'ThirdPartyNotices~')
    for p in sorted(package.rglob('*')):
        if p.suffix=='.meta' or any(x.startswith('.') or x.endswith('~') for x in p.relative_to(package).parts):continue
        meta(p,package)
    validate(package)
def generate(pack=False):
    need(DOTNET.is_file(),'Microsoft SDK not found: '+str(DOTNET))
    # Ensure provenance refers to committed source, not a dirty tree.
    need(not subprocess.check_output(['git','-C',str(ROOT),'status','--porcelain','--untracked-files=normal'],text=True).strip(),'Commit tracked source before packaging')
    commit=subprocess.check_output(['git','-C',str(ROOT),'rev-parse','HEAD'],text=True).strip()
    DIST.mkdir(exist_ok=True);final=DIST/'Unity';tar=DIST/'jp.takago.voiceengine-0.2.4-dev1.tgz'
    need(not final.exists() or (final/'Runtime/Plugins/VoiceEngine/manifest.json').is_file(),'Refusing to replace unrecognized dist/Unity')
    with tempfile.TemporaryDirectory(prefix='.unity-',dir=DIST) as temp:
        tmp=Path(temp);out=tmp/'managed';pkg=tmp/'package';backup=tmp/'previous'
        subprocess.run([str(DOTNET),'build',str(PROJECT),'-c','Release','-f','netstandard2.1','-p:CopyLocalLockFileAssemblies=true','-p:ContinuousIntegrationBuild=true','-o',str(out)],cwd=ROOT,check=True)
        assets=json.loads((PROJECT.parent/'obj/project.assets.json').read_text())
        stage(pkg,out,assets,commit)
        if pack:
            with tarfile.open(tmp/'package.tgz','w:gz') as archive:archive.add(pkg,arcname='package')
        if final.exists():final.rename(backup)
        try:pkg.rename(final)
        except BaseException:
            if backup.exists():backup.rename(final)
            raise
        if pack:os.replace(tmp/'package.tgz',tar)
    print('Unity package:',final/'package.json')
    if pack:print('UPM tarball:',tar)
if __name__=='__main__':
    try:
        if sys.argv[1:]==['build']:generate()
        elif sys.argv[1:]==['pack']:generate(True)
        elif sys.argv[1:]==['check']:validate(DIST/'Unity')
        else:raise SystemExit('usage: unity_package.py build|pack|check')
    except (RuntimeError,OSError,ValueError,subprocess.CalledProcessError) as e:raise SystemExit('STOP: '+str(e))
