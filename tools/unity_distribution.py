#!/usr/bin/env python3
"""Shared Unity packaging helpers for VoiceEngine and MotionAI. Build-time only."""
import json, shutil
from pathlib import Path

def need(ok,msg):
    if not ok: raise RuntimeError(msg)
def write(p,s): p.parent.mkdir(parents=True,exist_ok=True);p.write_text(s,encoding='utf-8')

def resolve_runtime_assets(assets, output, primary, required_projects=()):
    """Resolve the portable runtime closure from NuGet's selected target."""
    targets=assets['targets']; selected=[v for n,v in targets.items() if n.lower() in ('netstandard2.1','.netstandard,version=v2.1')]
    need(len(selected)==1,'Cannot identify unique netstandard2.1 restore target')
    runtime={primary:'project'}
    for package,info in selected[0].items():
        for asset in info.get('runtime',{}):
            name=Path(asset).name
            if not name.lower().endswith('.dll'):continue
            need(name not in runtime or runtime[name]==package,'Duplicate runtime assembly in restore graph: '+name)
            runtime[name]='project' if assets['libraries'][package].get('type')=='project' else package
        alternatives=[a for a in info.get('runtimeTargets',{}) if a.lower().endswith('.dll')]
        if alternatives:print('RID-specific alternatives not staged:',package,', '.join(alternatives))
    dlls=[output/name for name in sorted(runtime)]
    need(all(p.is_file() for p in dlls),'Restored runtime assets missing from build output: '+', '.join(p.name for p in dlls if not p.is_file()))
    for name in required_projects:need(runtime.get(name)=='project','Project runtime assembly missing: '+name)
    need('System.Text.Json.dll' in runtime,'System.Text.Json runtime dependency missing')
    extra=sorted(p.name for p in output.glob('*.dll') if p.name not in runtime)
    if extra:print('Not staged (not in resolved runtime graph):',', '.join(extra))
    return runtime,dlls

def stage_runtime_notices(manifest, assets, dest):
    import re
    import urllib.request
    import urllib.error
    import xml.etree.ElementTree as ET
    dest.mkdir(parents=True,exist_ok=True)
    # These are the Microsoft runtime packages selected by our netstandard2.1 build.
    runtime_ids={'microsoft.bcl.asyncinterfaces','system.io.pipelines',
                 'system.runtime.compilerservices.unsafe','system.text.encodings.web',
                 'system.text.json'}
    upstream_prefix={'https://github.com/dotnet/runtime':'',
                     'https://github.com/dotnet/dotnet':'src/runtime/'}
    maintenance_repo='https://github.com/dotnet/maintenance-packages'
    upstream_prefix[maintenance_repo]=''
    fetched={}

    def fetch(url, optional=False):
        if url not in fetched:
            print('Fetching pinned upstream license document:',url,flush=True)
            req=urllib.request.Request(url,headers={'User-Agent':'VoiceEngine-runtime-license-audit'})
            try:
                with urllib.request.urlopen(req,timeout=30) as response:
                    data=response.read(4*1024*1024+1)
            except urllib.error.HTTPError as exc:
                if optional and exc.code == 404:
                    return None
                raise
            need(0<len(data)<=4*1024*1024,'Invalid license document size: '+url)
            text=data.decode('utf-8-sig')
            need(bool(text.strip()) and not text.lstrip().lower().startswith(('<html','<!doctype','<?xml')),
                 'Invalid license document: '+url)
            fetched[url]=data
        return fetched[url]

    for package in sorted(set(manifest['sources'].values())-{'project'}):
        info=assets['libraries'][package]
        roots=[Path(root)/info['path'] for root in assets['packageFolders']]
        source=next((root for root in roots if root.is_dir()),None)
        need(source is not None,'Cannot find restored license files for '+package)
        nuspecs=list(source.glob('*.nuspec'))
        need(len(nuspecs)==1,'Expected exactly one NuGet metadata file for '+package)
        metadata=ET.parse(nuspecs[0]).getroot()
        # NuGet manifests can use different XML namespace versions.
        for element in metadata.iter():
            element.tag=element.tag.rsplit('}',1)[-1]
        metadata=metadata.find('metadata')
        need(metadata is not None,'Missing NuGet metadata: '+package)
        package_id,version=package.rsplit('/',1)
        need((metadata.findtext('id') or '').lower()==package_id.lower() and
             metadata.findtext('version')==version,'NuGet identity mismatch: '+package)
        license_node=metadata.find('license')
        kind=license_node.get('type','') if license_node is not None else ''
        value=(license_node.text or '').strip() if license_node is not None else ''
        target=dest/package.replace('/','-')
        target.mkdir(exist_ok=True)
        files=[f for f in source.iterdir() if f.is_file() and
               (f.name.lower().startswith(('license','notice','thirdparty','third-party','third_party','copyright'))
                or f.suffix.lower()=='.nuspec')]
        for f in files: shutil.copy2(f,target/f.name)
        license_files=[f for f in files if f.name.lower().startswith('license') and f.stat().st_size]
        notice_files=[f for f in files if f.name.lower().startswith(('notice','thirdparty','third-party','third_party')) and f.stat().st_size]
        provenance={'package':package,'license_type':kind,'license':value,'upstream_documents':{}}
        if kind=='file':
            declared=(source/value).resolve()
            need(bool(value) and declared.is_relative_to(source.resolve()) and declared.is_file() and declared.stat().st_size,
                 'Declared license file missing or invalid: '+package+' '+value)
            relative=declared.relative_to(source.resolve())
            output=target/relative
            output.parent.mkdir(parents=True,exist_ok=True)
            shutil.copy2(declared,output)
            license_files.append(declared)
        elif kind=='expression':
            need(bool(value),'Empty NuGet license expression: '+package)
        if package_id.lower() in runtime_ids and kind=='expression' and value=='MIT':
            if not license_files or not notice_files:
                repo=metadata.find('repository')
                url=repo.get('url','').rstrip('/') if repo is not None else ''
                if url.endswith('.git'): url=url[:-4]
                commit=repo.get('commit','') if repo is not None else ''
                need(url in upstream_prefix and re.fullmatch(r'[0-9a-fA-F]{40}',commit) is not None,
                     'Missing trusted pinned Microsoft source repository/commit for '+package+'; inspect '+str(nuspecs[0]))
                maintenance=(url==maintenance_repo)
                # Unsafe 6.1.2 is published from maintenance-packages, not runtime.
                # Its pinned upstream uses LICENSE and does not necessarily have
                # the runtime repository's standalone third-party notice file.
                if maintenance:
                    need(package_id.lower()=='system.runtime.compilerservices.unsafe' and
                         version=='6.1.2' and commit.lower()=='f62ca0009b038cab4725a720f386623a969d73ad',
                         'Unreviewed maintenance-packages version/commit: '+package)
                base='https://raw.githubusercontent.com/'+url.removeprefix('https://github.com/')+'/'+commit+'/'+upstream_prefix[url]
                if not license_files:
                    doc=base+('LICENSE' if maintenance else 'LICENSE.TXT')
                    data=fetch(doc)
                    need(b'Permission is hereby granted' in data and b'Copyright' in data,
                         'Expected MIT license with copyright notice: '+doc)
                    (target/'LICENSE.TXT').write_bytes(data)
                    provenance['upstream_documents']['LICENSE.TXT']=doc
                if not notice_files:
                    doc=base+'THIRD-PARTY-NOTICES.TXT'
                    data=fetch(doc,optional=maintenance)
                    if data is not None:
                        (target/'THIRD-PARTY-NOTICES.TXT').write_bytes(data)
                        provenance['upstream_documents']['THIRD-PARTY-NOTICES.TXT']=doc
                    else:
                        # Only a 404 for this reviewed source is tolerated.
                        # Preserve every notice shipped in the NuGet package.
                        provenance['upstream_notice_not_found']=doc
                        print('No standalone upstream notice at:',doc,flush=True)
        else:
            need(bool(license_files),'No local license text for '+package+'; review its NuGet license before distribution')
        write(target/'license-provenance.json',json.dumps(provenance,indent=2)+'\n')
        print('License:',package,kind,value,flush=True)
    print('Third-party license and notice files:',dest)
