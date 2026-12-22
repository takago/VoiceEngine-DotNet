#!/usr/bin/env python3
"""Offline staging tests using synthetic bytes, not real managed DLLs."""
import json,tempfile,unittest
from pathlib import Path
from unity_package import ROOT,stage,validate
from unity_distribution import resolve_runtime_assets
class Packaging(unittest.TestCase):
    def test_staging(self):
        with tempfile.TemporaryDirectory() as t:
            p=Path(t);out=p/'out';out.mkdir();nuget=p/'nuget';n=nuget/'system.text.json/10.0.16';n.mkdir(parents=True)
            for name in ('VoiceEngine.Core.dll','System.Text.Json.dll','Unrelated.dll'):(out/name).write_bytes(name.encode())
            # Local fake restore graph with a license and notice, no network access.
            (n/'system.text.json.nuspec').write_text('<package><metadata><id>System.Text.Json</id><version>10.0.16</version><license type="expression">MIT</license></metadata></package>')
            (n/'LICENSE.TXT').write_bytes((ROOT/'LICENSE').read_bytes());(n/'THIRD-PARTY-NOTICES.TXT').write_text('Synthetic test fixture; not for distribution.\n')
            assets={'targets':{'netstandard2.1':{'System.Text.Json/10.0.16':{'runtime':{'lib/netstandard2.0/System.Text.Json.dll':{}}}}},'libraries':{'System.Text.Json/10.0.16':{'type':'package','path':'system.text.json/10.0.16'}},'packageFolders':{str(nuget):{}}}
            pkg=p/'package';stage(pkg,out,assets,'0'*40)
            plugins=pkg/'Runtime/Plugins/VoiceEngine'
            self.assertFalse((plugins/'Unrelated.dll').exists())
            (plugins/'VoiceEngine.Core.dll').write_bytes(b'tampered')
            with self.assertRaisesRegex(RuntimeError,'hash mismatch'):validate(pkg)
            (out/'System.Text.Json.dll').unlink()
            with self.assertRaisesRegex(RuntimeError,'missing from build output'):resolve_runtime_assets(assets,out,'VoiceEngine.Core.dll')
if __name__=='__main__':unittest.main()
