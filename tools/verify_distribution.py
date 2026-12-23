#!/usr/bin/env python3
"""Check standalone packages, and consume the Core NuGet without ProjectReference."""
import hashlib,json,os,subprocess,tarfile,tempfile,zipfile,xml.etree.ElementTree as ET
from pathlib import Path
from unity_package import ROOT,DIST,DOTNET,validate,need

def check_nuget():
    for name,dependencies in [('VoiceEngine.Core',set()),('VoiceEngine.StereoKit',{'VoiceEngine.Core','StereoKit'})]:
        path=DIST/'nuget'/f'{name}.0.2.4-dev1.nupkg'
        with zipfile.ZipFile(path) as z:
            need(z.testzip() is None,'Broken NuGet '+name)
            need('LICENSE' in z.namelist() and 'NUGET.md' in z.namelist(),'Missing package license/readme '+name)
            manifests=[n for n in z.namelist() if n.endswith('.nuspec')];need(len(manifests)==1,'Missing NuSpec '+name)
            metadata=ET.fromstring(z.read(manifests[0])).find('{*}metadata')
            need(metadata.findtext('{*}id')==name and metadata.findtext('{*}version')=='0.2.4-dev1','NuGet identity '+name)
            deps={x.get('id') for x in metadata.findall('.//{*}dependency')}
            need(dependencies<=deps and not any(x.startswith('MotionAI.') for x in deps),'NuGet dependencies '+name)
            for tfm in (['netstandard2.1','net10.0'] if name=='VoiceEngine.Core' else ['net10.0']):
                need(f'lib/{tfm}/{name}.dll' in z.namelist(),'Missing assembly '+tfm+'/'+name)
            need(not any(Path(n).name in {'settings.json','audio-setup-tts.json','.env'} or Path(n).suffix.lower() in {'.wav','.vrm','.vrma'} for n in z.namelist()),'Private files in '+name)
    print('Standalone NuGet identities, dependency boundaries and target frameworks: PASS')

def check_upm():
    package=DIST/'Unity';validate(package)
    manifest=json.loads((package/'Runtime/Plugins/VoiceEngine/manifest.json').read_text())
    head=subprocess.check_output(['git','-C',str(ROOT),'rev-parse','HEAD'],text=True).strip()
    need(manifest['voiceengine_commit']==head,'Stale UPM source commit')
    expected={p.relative_to(package).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in package.rglob('*') if p.is_file()}
    actual={}
    with tarfile.open(DIST/'jp.takago.voiceengine-0.2.4-dev1.tgz','r:gz') as archive:
        for entry in archive:
            need(entry.name=='package' or entry.name.startswith('package/'),'Tar entry outside package')
            need('..' not in Path(entry.name).parts and (entry.isdir() or entry.isfile()),'Unsafe tar entry')
            if entry.isfile():
                name=entry.name.removeprefix('package/');need(name not in actual,'Duplicate tar file')
                actual[name]=hashlib.sha256(archive.extractfile(entry).read()).hexdigest()
    need(actual==expected,'UPM tarball differs from staged package')
    print('UPM tarball and source commit: PASS')

def consumer():
    with tempfile.TemporaryDirectory(prefix='nuget-consumer-',dir=DIST) as t:
        p=Path(t);project=p/'Consumer.csproj'
        project.write_text('''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><PackageReference Include="VoiceEngine.Core" Version="0.2.4-dev1" /></ItemGroup></Project>''')
        (p/'Program.cs').write_text('''using MotionAI.DotNet;
using MotionAI.DotNet.UChat;
var aec = new AcousticEchoCanceller();
var reference = new float[aec.ReferenceHistorySamples];
var mic = new float[AcousticEchoCanceller.FrameSamples];
var output = new float[mic.Length];
aec.Process(reference, mic, output);
if (output.Any(x => x != 0) || aec.Diagnostics.Frames != 1) throw new Exception("AEC smoke failed");
using var chat = new UChatEngine(new UChatSettings());
if (chat.Connected) throw new Exception("Unexpected connection");
Console.WriteLine("NuGet consumer smoke: PASS");
''')
        subprocess.run([str(DOTNET),'restore',str(project),'--source',str(DIST/'nuget'),'--packages',str(p/'packages')],cwd=p,check=True)
        subprocess.run([str(DOTNET),'run','--no-restore','-c','Release','--project',str(project)],cwd=p,check=True)
if __name__=='__main__':
    check_nuget();check_upm();consumer()
