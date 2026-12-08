"""Check real manager request shapes on the paired CLI, with no guest or live workspace."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

root = Path(__file__).resolve().parent.parent
engine = (Path(sys.argv[2]) if len(sys.argv)>2 else root/'vendor/violet.exe').resolve(strict=True)
digest = hashlib.sha256(engine.read_bytes()).hexdigest()
if 'EngineHash="'+digest+'"' not in (root/'src/Engine.cs').read_text('utf-8'):
    raise RuntimeError('Unexpected CLI build')
calls = [json.loads(s) for s in Path(sys.argv[1]).read_text('utf-8-sig').splitlines()]
ops = {'android_wait','guest_exec','android_info','app_catalog','app_info','app_stop','app_remove'}
if {row['op'] for row in calls} != ops:
    raise RuntimeError('Incomplete managed regression trace')
with tempfile.TemporaryDirectory(dir=root/'.run') as home:
    env = dict(os.environ,VIOLET_HOME=home,VIOLET_EXEC='viodroid')
    def refuse(op, args, expected):
        result = subprocess.run([str(engine),op,'--json-stdin'],cwd=home,env=env,
                                input=json.dumps(args).encode(),capture_output=True,timeout=10)
        if not result.returncode or json.loads(result.stderr)['error']!=expected:
            raise RuntimeError((op,result.returncode,result.stderr))
    for row in calls:
        args,op = row['args'],row['op']
        if args.get('name')!='viodroid' or args.get('if_birth') not in ('42','45') or args.get('if_disk_id')!='b'*32:
            raise RuntimeError('Only synthetic requests may be replayed')
        # No process exists. Reaching the identity check proves validation succeeded.
        refuse(op,args,'process identity changed, operation refused')
    for op in sorted(ops):
        args=next(r['args'].copy() for r in calls if r['op']==op)
        del args['if_birth']
        refuse(op,args,'instance disk changed')
        print('PASS',op,'accepts the request and refuses stale process/disk')
    refuse('android_wait',{'name':'viodroid','if_birth':42},'wrong type: if_birth')
    refuse('android_wait',{'name':'viodroid','if_birht':'45'},'unknown field if_birht')
    print('Passed',len(calls),'captured requests, 7 disk guards and 2 malformed inputs')
