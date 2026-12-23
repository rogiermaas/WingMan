"""Exercise the local monitor and the SSH reader with isolated sample data."""
import base64
import gzip
import json
from pathlib import Path
import runpy
import sys
import tempfile
import time
import unittest
from unittest.mock import patch
import subprocess

app = runpy.run_path(str(Path(__file__).with_name("diagnostic-import.py")))


def point(stamp):
    return dict(Unix=stamp, Pilots=3, RelayCPU=0.25, HostCPU=12.5, RelayRSS=8<<20,
                HostUsed=4<<30, HostRAM=8<<30, RelayIn=245, RelayOut=480, HostIn=940, HostOut=780)


class Monitor(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.root = Path(work.name)
        self.now = int(time.time())
        self.inbox = self.root / "reports"
        self.inbox.mkdir()

    def test_distinguish_telemetry_outages_and_empty_737_panel(self):
        session = "b"*32
        row = [0,8,5]+[0]*18
        row[16] = (1<<17)|(1<<19)|(1<<24)|(1<<27)
        obj = dict(schema=3,version="1.1.13",session=session,part=0,final=True,
                   samples=[],events=[row,[0,8,5]+[0]*18])
        path = self.inbox / f"part-{session}-000000000.json.gz"
        path.write_bytes(gzip.compress(json.dumps(obj).encode()))
        summary = app["analyse"](self.inbox)["sessions"][session]
        self.assertEqual(summary["observations"],dict(preparing=1,empty737Packet=1,
                         relayDisconnected=1,leadUnavailable=1))

    def test_apron_diagnostics(self):
        session = "a"*32
        row = [0,4,14,15,160,87,1,128,0,-1906,914,12769,2,5,0,3,7,2,1,4,1,1,10,15,0,1,2]
        obj = dict(schema=3,version="1.1.19",session=session,part=0,final=True,samples=[],events=[row])
        path = self.inbox / f"part-{session}-000000000.json.gz"
        path.write_bytes(gzip.compress(json.dumps(obj).encode()))
        a = app["analyse"](self.inbox)["sessions"][session]["apron"]
        self.assertEqual(a["doorsMm"],[[0,-1906,914,12769]])
        self.assertEqual((a["layouts"],a["ownStages"],a["peerStages"],a["maxMatched"]),([160],128,4,1))
        self.assertEqual((a["queuedJetways"],a["received"],a["discarded"],a["maxActors"]),(3,7,2,10))
        row.pop()
        path.write_bytes(gzip.compress(json.dumps(obj).encode()))
        self.assertEqual(app["analyse"](self.inbox)["unreadable"],1)

    def test_bounds_and_types(self):
        p = point(self.now)
        values = [point(self.now-86401), dict(p, Pilots=-1), dict(p, HostCPU=101),
                  dict(p, HostRAM=1), dict(p, extra=5), dict(p, RelayIn="<script>"),
                  dict(p, RelayCPU=float("nan")), point(self.now+600)]
        self.assertIsNone(app["save_monitor"](self.root, values, self.now))
        self.assertIn("Nog geen metingen", (self.root/"server-monitor.html").read_text(encoding="utf-8"))
        app["save_monitor"](self.root, values+[p, p, point(self.now-180)], self.now)
        rows = app["history"](self.root, self.now)
        self.assertEqual(rows, [point(self.now-180), p])
        page = app["monitor_page"](rows, self.now+1500)
        self.assertIn("Verouderde meting", page)
        self.assertNotIn("<script>", page)
        self.assertEqual(page.count("<svg"), 9)

    def test_incremental_ssh_reader(self):
        monitor = self.root / "monitor"
        monitor.mkdir()
        (self.root / "diagnostics").mkdir()
        now = self.now
        p = point(now-60)
        day = time.strftime("%Y-%m-%d",time.gmtime(now-60))
        log = monitor / (day+".jsonl")
        log.write_bytes(json.dumps(p).encode()+b"\n"+b'{"incomplete"')
        original = subprocess.Popen
        def fake_ssh(args, **opts):
            # Run the actual remote reader locally, with only a temporary data
            # root. The test only requests metrics and cannot delete reports.
            code = base64.b64decode(args[-1].split("'")[1]).decode()
            code = code.replace("/var/lib/wingman/",self.root.as_posix()+"/")
            prefix = "import os;os.O_NOFOLLOW=getattr(os,'O_NOFOLLOW',0);os.O_NONBLOCK=getattr(os,'O_NONBLOCK',0)\n"
            return original([sys.executable,"-I","-c",prefix+code],**opts)
        with patch.object(subprocess,"Popen",fake_ssh):
            result = app["pull"](self.inbox,"testhost",False)
            self.assertEqual(result["lastServerSample"],p["Unix"])
            self.assertEqual(result["removed"],0)
            log.write_bytes(json.dumps(dict(p, Pilots=6)).encode()+b"\n")
            app["pull"](self.inbox,"testhost",False)
            self.assertEqual(app["history"](self.root,now),[p])
            self.assertTrue(log.exists())

if __name__=="__main__":
    unittest.main()
