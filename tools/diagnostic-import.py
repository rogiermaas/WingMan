"""Import WingMan diagnostics and resource counters over one SSH connection."""
import argparse
import base64
import gzip
import hashlib
import io
import json
import math
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time

NAME = r"(?:flight-[0-9A-F]{20}\.json|part-[0-9a-f]{32}-[0-9]{9}\.json\.gz)"
LIMIT = 16 << 20
WIDTHS = (0,15,33,36,11,21,14,9,5,21,21,22,12,6,27)
AIRCRAFT = ("Standard","787-10","PMDG 737-800","PMDG NG3","Fenix A321","Fenix","iniBuilds","787","737","A321")
AXES = ("unknown","IAS","Mach","Heading","Altitude","VS","AP","AT","VS mode")
BOEING_LAMPS = ("hdgSel","hdgHold","track","lnavArmed","vnavArmed","flch","vsFpa","altHold")

# One SSH connection. Only acknowledge the exact bytes that are safe on disk.
# There is no remote URL, shell command or filename supplied by an uploader.
REMOTE = r"""
import os,sys,stat,re,json,hashlib,base64,time
os.chdir('/var/lib/wingman/diagnostics')
pattern=re.compile(PATTERN)
for name in sorted(os.listdir('.')):
    if not pattern.fullmatch(name): continue
    try:
        s=os.lstat(name)
        if not stat.S_ISREG(s.st_mode) or not 0<s.st_size<=16777216: continue
        with os.fdopen(os.open(name,os.O_RDONLY|os.O_NOFOLLOW),'rb') as f:
            if not os.path.samestat(s,os.fstat(f.fileno())): continue
            data=f.read(16777217)
        if len(data)!=s.st_size: continue
        digest=hashlib.sha256(data).hexdigest()
        print(json.dumps([name,int(s.st_mtime),digest,len(data)]),flush=True)
        request=sys.stdin.readline().strip()
        if request=='skip': continue
        if request!='get': sys.exit(2)
        print(base64.b64encode(data).decode('ascii'),flush=True)
        answer=sys.stdin.readline().strip()
        if not answer: sys.exit(2)
        if answer=='remove '+digest:
            current=os.lstat(name)
            if (os.path.samestat(s,current) and current.st_mtime_ns==s.st_mtime_ns and
                current.st_size==s.st_size and stat.S_ISREG(current.st_mode)):
                with os.fdopen(os.open(name,os.O_RDONLY|os.O_NOFOLLOW),'rb') as f:
                    if hashlib.sha256(f.read(16777217)).hexdigest()==digest:
                        os.unlink(name)
                        print('removed',flush=True)
                        continue
            print('kept',flush=True)
        else: print('kept',flush=True)
    except FileNotFoundError:
        sys.exit(3)
# Resource metrics are independent of flight reports. An older relay has no
# history. Never delete or acknowledge monitor files via this channel.
try:
    now=int(time.time())
    cutoff=max(MONITOR_SINCE,now-86400)
    for date in sorted({time.strftime('%Y-%m-%d',time.gmtime(t)) for t in (cutoff,now)}):
        path='/var/lib/wingman/monitor/'+date+'.jsonl'
        if not os.path.exists(path): continue
        with os.fdopen(os.open(path,os.O_RDONLY|os.O_NOFOLLOW|os.O_NONBLOCK),'rb') as f:
            s=os.fstat(f.fileno())
            if not stat.S_ISREG(s.st_mode) or s.st_size>1048576: continue
            start=max(0,s.st_size-(max(0,now-cutoff)//60+3)*512)
            if start:
                f.seek(start)
                f.readline()
            for line in f:
                if len(line)>512 or not line.endswith(b'\n'): continue
                try:
                    row=json.loads(line.decode('ascii'))
                    if cutoff<row['Unix']<=now:
                        print('metric '+json.dumps(row,separators=(',',':')))
                except (KeyError,ValueError,TypeError):
                    print('metric-error')
except OSError:
    print('metric-error')
print('done',flush=True)
""".replace("PATTERN",repr(NAME))


def validate(name, data):
    if not re.fullmatch(NAME, name) or not 0 < len(data) <= LIMIT:
        raise ValueError("unexpected report")
    if name.endswith(".gz"):
        with gzip.GzipFile(fileobj=io.BytesIO(data)) as f:
            data = f.read(262145)
        if len(data) > 262144:
            raise ValueError("oversized part")
    obj = json.loads(data)
    if type(obj) is not dict or not re.fullmatch(r"[0-9]{1,5}(?:\.[0-9]{1,5}){2,3}",obj["version"]):
        raise ValueError("invalid version")
    schema = obj["schema"]
    allowed = {"schema","version","samples","events"}
    if schema == 3:
        allowed.update(("session","part","final"))
        if (type(obj["part"]) is not int or type(obj["final"]) is not bool or
                name != 'part-{}-{:09d}.json.gz'.format(obj["session"],obj["part"])):
            raise ValueError("part mismatch")
    elif schema not in (1,2) or not name.endswith(".json"):
        raise ValueError("unknown report")
    if set(obj)-allowed:
        raise ValueError("unexpected fields")
    samples,events = obj["samples"],obj.get("events",[])
    if not isinstance(samples,list) or not isinstance(events,list) or len(samples)>7200 or len(events)>90000:
        raise ValueError("invalid rows")
    if schema<3 and not samples or schema==1 and events or schema==2 and not events:
        raise ValueError("empty or incompatible report")
    if schema==3 and not samples and not events and not obj["final"]:
        raise ValueError("empty part")
    for group in (samples,events):
        for row in group:
            if not isinstance(row,list) or len(row)<3 or not all(type(v) in (float,int) and math.isfinite(v) for v in row):
                raise ValueError("non-numeric report")
            if group is samples:
                if len(row)!=24:
                    raise ValueError("sample mismatch")
            elif (row[0]<0 or row[1] not in range(len(AIRCRAFT)) or row[2] not in range(1,len(WIDTHS))
                  or (schema<3 and row[2]>9) or len(row)!=WIDTHS[int(row[2])]):
                raise ValueError("event mismatch")
    return obj


def atomic(path, data):
    with tempfile.NamedTemporaryFile(dir=path.parent,delete=False) as out:
        temp=Path(out.name)
        try:
            out.write(data)
            out.flush()
            os.fsync(out.fileno())
        except Exception:
            out.close()
            temp.unlink(missing_ok=True)
            raise
    try:
        os.replace(temp,path)
    finally:
        temp.unlink(missing_ok=True)


def store(directory,name,stamp,digest,data):
    if hashlib.sha256(data).hexdigest()!=digest:
        raise ValueError("digest mismatch")
    validate(name,data)
    dest=directory/name
    if dest.is_symlink():
        raise ValueError("unexpected link")
    if not dest.exists():
        atomic(dest,data)
        os.utime(dest,(time.time(),min(stamp,time.time())))
    saved=dest.read_bytes()
    if hashlib.sha256(saved).hexdigest()!=digest:
        raise ValueError("stored bytes differ")
    validate(name,saved)


METRIC_FIELDS = {'Unix','Pilots','RelayCPU','HostCPU','RelayRSS','HostUsed','HostRAM',
                 'RelayIn','RelayOut','HostIn','HostOut'}


def valid_metric(row, now):
    return (type(row) is dict and set(row)==METRIC_FIELDS and
            all(type(v) in (float,int) and 0<=v<=2**60 for v in row.values()) and
            all(type(v) is int for k,v in row.items() if not k.endswith("CPU")) and
            row['Unix']<=now+120 and row['HostCPU']<=100 and row['RelayCPU']<=101 and
            0<row['HostUsed']<=row['HostRAM'] and row['RelayRSS']>0)


def history(base, now):
    try:
        path=base/'server-monitor.json'
        if path.stat().st_size>1048576: return []
        rows=json.loads(path.read_bytes())
        return [r for r in rows if valid_metric(r,now) and r['Unix']>now-86400]
    except (OSError,ValueError,TypeError):
        return []


def monitor_page(rows, now):
    def when(stamp):
        return time.strftime('%d-%m %H:%M',time.localtime(stamp))
    def number(x,unit):
        if unit=='%': return f'{x:.3f}'.replace('.',',')+' %'
        if unit=='MiB': return f'{x/1048576:.1f}'.replace('.',',')+' MiB'
        if unit=='B/s':
            for suffix in ('B/s','KiB/s','MiB/s','GiB/s'):
                if x<1024 or suffix=='GiB/s': return f'{x:.1f}'.replace('.',',')+' '+suffix
                x/=1024
        return str(x)
    def line(key):
        high=max(1,max(row[key] for row in rows))
        path=[]
        last=0
        for row in rows:
            x=(row['Unix']-now+86400)/144
            y=34-32*row[key]/high
            # Keep gaps visible, even if the relay stopped for only a few minutes.
            if row['Unix']-last>90: path.append(f'M{x:.1f},{y:.1f}h0.5')
            else: path.append(f'L{x:.1f},{y:.1f}')
            last=row['Unix']
        return '<svg viewBox="0 0 602 36" preserveAspectRatio="none" aria-hidden="true"><path d="'+''.join(path)+'"/></svg>'
    def section(title, fields):
        html='<section><h2>'+title+'</h2><table><thead><tr><th>Meting</th><th>Laatste</th><th>Piek</th><th>Afgelopen 24 uur</th></tr></thead><tbody>'
        for key,label,unit in fields:
            peak=max(rows,key=lambda row:row[key])
            html+=('<tr><th>'+label+'</th><td>'+number(rows[-1][key],unit)+'</td><td title="'+when(peak['Unix'])+'">'+
                   number(peak[key],unit)+'</td><td>'+line(key)+'</td></tr>')
        return html+'</tbody></table></section>'
    page="""<!doctype html><html lang="nl"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="refresh" content="900"><title>WingMan · Servermonitor</title>
<style>
*{box-sizing:border-box}body{margin:0 auto;padding:32px 4%;max-width:1120px;font:15px/1.45 'Segoe UI',sans-serif;background:#0a1322;color:#edf5ff;font-variant-numeric:tabular-nums}
header{display:flex;align-items:baseline;justify-content:space-between;flex-wrap:wrap}strong{color:#7fe0c8}h1{font-size:26px;margin:0}h2{font-size:18px;margin:0 0 10px}
section{padding:18px 20px;margin-top:16px;border:1px solid #293c53;border-radius:12px;background:#101f32}p,small,thead{color:#adc1db}
table{width:100%;border-collapse:collapse;table-layout:fixed}td,th{padding:5px;text-align:right;font-weight:500;white-space:nowrap}th:first-child{text-align:left}
tbody tr{border-top:1px solid #23354b}th:last-child{width:43%}td:nth-child(2){color:#7fe0c8}svg{display:block;width:100%;height:34px;background:repeating-linear-gradient(90deg,#304159 0 1px,transparent 1px 25%)}
path{fill:none;stroke:#7fe0c8;stroke-width:1.75;vector-effect:non-scaling-stroke}section+section path{stroke:#80bbff}
@media(max-width:710px){body{padding:14px 8px;font-size:12px}section{padding:10px;overflow:auto}table{min-width:450px}th:last-child{width:32%}}
</style><header><h1>WingMan · Servermonitor</h1><small>Opgehaald op """+when(now)+'</small></header>'
    if not rows:
        return page+'<section><h2>Nog geen metingen</h2><p>De monitor wacht op de eerste gegevens van de WingMan-server. De pc controleert elk kwartier.</p></section></html>'
    latest=rows[-1]
    stale=' · Verouderde meting' if now-latest['Unix']>1200 else ''
    page+=f'<p><strong>Laatste meting om {when(latest["Unix"])}{stale}</strong> · {len(rows)} meetpunten · Lokale tijd</p>'
    page+=section('WingMan-server',[('Pilots','Piloten',''),('RelayCPU','CPU','%'),('RelayRSS','Geheugen','MiB'),
                    ('RelayIn','Ontvangen','B/s'),('RelayOut','Verzonden','B/s')])
    page+=section('Hele VPS · '+number(latest['HostRAM'],'MiB')+' RAM',[('HostCPU','CPU','%'),('HostUsed','In gebruik','MiB'),
                    ('HostIn','Ontvangen','B/s'),('HostOut','Verzonden','B/s')])
    return page+"""<p>CPU is een percentage van alle processorkernen samen. Geheugen van WingMan is het RAM dat het proces gebruikt. De VPS toont totaal min beschikbaar.</p>
<p>CPU en verkeer zijn minuutgemiddelden. WingMan telt gegevens op de verbindingen met de relay. De VPS telt alle netwerkinterfaces behalve lokaal verkeer via loopback. De grafieken hebben elk een eigen schaal. Wijs een piekwaarde aan voor het tijdstip.</p></html>"""


def save_monitor(base, rows, now):
    dedup={r['Unix']:r for r in rows if valid_metric(r,now) and r['Unix']>now-86400}
    rows=[dedup[k] for k in sorted(dedup)[-1440:]]
    atomic(base/'server-monitor.json',json.dumps(rows,separators=(',',':')).encode())
    atomic(base/'server-monitor.html',monitor_page(rows,now).encode())
    return rows[-1]['Unix'] if rows else None


def pull(directory,host,remove):
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]*",host):
        raise ValueError("use an SSH host alias")
    rows=history(directory.parent,int(time.time()))
    since=max((r['Unix'] for r in rows),default=0)
    code=base64.b64encode(REMOTE.replace('MONITOR_SINCE',str(since)).encode()).decode()
    command=["ssh","-T","-o","BatchMode=yes","-o","StrictHostKeyChecking=yes","-o","ConnectTimeout=12",
             "-o","ServerAliveInterval=20","-o","ServerAliveCountMax=2",host,
             "python3 -c \"import base64;exec(base64.b64decode('"+code+"'))\""]
    results={"checked":0,"removed":0,"errors":0}
    with subprocess.Popen(command,stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                          creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0)) as proc:
        def reply(s):
            proc.stdin.write(s.encode()+b"\n")
            proc.stdin.flush()
        try:
            while True:
                header=proc.stdout.readline(512)
                if header.rstrip(b"\r\n")==b"done": break
                if not header: raise RuntimeError("SSH interrupted")
                if header.startswith(b'metric'):
                    try:
                        point=json.loads(header[7:])
                        if not valid_metric(point,int(time.time())): raise ValueError("invalid point")
                        rows.append(point)
                    except (ValueError,TypeError):
                        results["monitorError"]=True
                    continue
                name,stamp,digest,size=json.loads(header)
                if not re.fullmatch(NAME,name) or not 0<size<=LIMIT or not re.fullmatch("[a-f0-9]{64}",digest):
                    raise ValueError("invalid header")
                dest=directory/name
                if not remove and dest.is_file() and not dest.is_symlink() and dest.stat().st_size==size and hashlib.sha256(dest.read_bytes()).hexdigest()==digest:
                    reply("skip")
                    continue
                reply("get")
                payload=proc.stdout.readline(4*((size+2)//3)+2)
                try:
                    data=base64.b64decode(payload.strip(),validate=True)
                    if len(data)!=size: raise ValueError("short read")
                    store(directory,name,stamp,digest,data)
                except (ValueError,OSError,EOFError,KeyError,TypeError,OverflowError):
                    results["errors"]+=1
                    reply("keep")
                else:
                    results["checked"]+=1
                    reply("remove "+digest if remove else "keep")
                answer=proc.stdout.readline(16).strip()
                if answer==b"removed": results["removed"]+=1
                elif answer!=b"kept": raise RuntimeError("missing receipt")
                elif remove and results["checked"]>results["removed"]: results["errors"]+=1
        finally:
            proc.stdin.close()
        if proc.wait(timeout=10): raise RuntimeError("SSH failed")
    try:
        results["lastServerSample"]=save_monitor(directory.parent,rows,int(time.time()))
    except OSError:
        results["monitorError"]=True
    return results


# FlightObservation in FlightContext.cs. Counts are reports of a condition,
# not durations or unique outages. No pilot identity or location is recorded.
FLIGHT_OBSERVATIONS=("preparing","no737Panel","empty737Packet","invalid737Packet","speedConflict",
                     "positionRejected","staleLead","relayDisconnected","leadOffline","sharingOff",
                     "leadUnavailable","leadPausedOrAccelerated")

def analyse(directory):
    groups={}
    errors=0
    for f in directory.iterdir():
        if not re.fullmatch(NAME,f.name) or f.is_symlink() or not f.is_file(): continue
        try:
            if f.stat().st_size>LIMIT: raise ValueError("too large")
            obj=validate(f.name,f.read_bytes())
        except (ValueError,OSError,EOFError,KeyError,TypeError,OverflowError):
            errors+=1
            continue
        group=groups.setdefault(obj.get("session",f.stem),dict(version=obj["version"],samples=0,events=0,
            aircraft=set(),parts=set(),final=None,commands={},faults=0,missedRows=0,maxAgeMs=0,peakErrorsFt=[0,0,0]))
        if obj["schema"]==3:
            group["parts"].add(obj["part"])
            if obj["final"]: group["final"]=obj["part"]
        group["samples"]+=len(obj["samples"])
        for row in obj["samples"]:
            for index,value in enumerate(row[9:12]):
                if value!=-99999:
                    group["peakErrorsFt"][index]=max(group["peakErrorsFt"][index],abs(value))
        for row in obj.get("events",[]):
            group["events"]+=1
            group["aircraft"].add(AIRCRAFT[int(row[1])])
            if row[2]==5 and int(row[16]) >= 1<<17:
                counts=group.setdefault("observations",{})
                for bit,label in enumerate(FLIGHT_OBSERVATIONS,17):
                    if int(row[16]) & (1<<bit): counts[label]=counts.get(label,0)+1
            if row[2]==5 and row[1] in (1,7) and int(row[16]) & 256:
                # Counts are observed packets, not commands or time spent in a mode.
                lamps=group.setdefault("boeing787",dict(packets=0,**dict.fromkeys(BOEING_LAMPS,0)))
                lamps["packets"]+=1
                for bit,label in enumerate(BOEING_LAMPS,9):
                    if int(row[16]) & (1<<bit): lamps[label]+=1
            if row[2]==7 and row[4] in range(1,len(AXES)) and row[6] in range(5):
                axis=group["commands"].setdefault(AXES[int(row[4])],dict(sent=0,matched=0,timeouts=0,failed=0,superseded=0,ms=[]))
                axis[("sent","matched","timeouts","failed","superseded")[int(row[6])]]+=1
                if row[6]==1: axis["ms"].append(row[8])
            if row[2]==8: group["faults"]+=1
            if row[2]==12: group["maxAgeMs"]=max(group["maxAgeMs"],row[3])
            if row[2]==13: group["missedRows"]+=max(0,row[4])
            if row[2]==14:
                apron=group.setdefault("apron",dict(observations=0,stale=0,layouts=[],maxBridges=0,
                    ownStages=0,peerStages=0,maxMatched=0,maxConfirmed=0,queuedJetways=0,received=0,
                    discarded=0,skipped=0,maxActors=0,maxDrawn=0,maxUnavailable=0,doorsMm=[]))
                apron["observations"]+=1
                if not int(row[3])&8: apron["stale"]+=1
                if row[4] in (160,172) and row[4] not in apron["layouts"]: apron["layouts"].append(row[4])
                apron["ownStages"]|=int(row[7])&255
                apron["peerStages"]|=int(row[19])&255
                if row[8]>=0 and all(abs(x)<90000 for x in row[9:12]):
                    door=row[8:12]
                    if door not in apron["doorsMm"] and len(apron["doorsMm"])<8: apron["doorsMm"].append(door)
                for key,index in (("maxBridges",5),("maxMatched",20),("maxConfirmed",21),("maxActors",22),
                                  ("maxDrawn",23),("maxUnavailable",24)):
                    apron[key]=max(apron[key],row[index])
                for key,index in (("queuedJetways",15),("received",16),("discarded",17),("skipped",26)):
                    apron[key]+=max(0,row[index])
    for g in groups.values():
        g["aircraft"]=sorted(g["aircraft"])
        ids=g.pop("parts")
        g["parts"]=len(ids)
        if ids:
            g["missingParts"]=max(ids)+1-len(ids)
            g["complete"]=g["final"]==max(ids) and not g["missingParts"] and not g["missedRows"]
        for axis in g["commands"].values():
            times=sorted(axis.pop("ms"))
            if times: axis["p95Ms"]=times[math.ceil(0.95*len(times))-1]
    return {"sessions":groups,"unreadable":errors}


def expire(folder):
    # Preserve the disclosed retention window across the transfer. Restrict
    # automatic expiry to validated reports in this dedicated inbox.
    for path in folder.iterdir():
        if not re.fullmatch(NAME,path.name) or path.is_symlink() or not path.is_file(): continue
        if path.stat().st_mtime < time.time()-14*86400 and path.stat().st_size<=LIMIT:
            validate(path.name,path.read_bytes())
            path.unlink()


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--host",help="SSH alias of the publisher's relay")
    parser.add_argument("--remove-verified",action="store_true")
    parser.add_argument("--expire-reports",action="store_true")
    parser.add_argument("--directory",type=Path,required=True)
    args=parser.parse_args()
    base=args.directory.resolve()
    folder=base/"reports"
    folder.mkdir(mode=0o700,parents=True,exist_ok=True)
    if folder.is_symlink() or folder.resolve().parent!=base: raise ValueError("unsafe folder")
    status=base/"import-status.json"
    stats={"checked":0,"removed":0,"errors":0}
    try:
        if args.expire_reports: expire(folder)
        if args.host: stats=pull(folder,args.host,args.remove_verified)
        analysis=analyse(folder)
        atomic(base/"analysis.json",json.dumps(analysis,indent=2).encode())
        stats["sessions"]=len(analysis["sessions"])
        stats["unreadable"]=analysis["unreadable"]
        stats["ok"]=not (stats["errors"] or stats["unreadable"])
    except Exception as error:
        stats.update(ok=False,failure=type(error).__name__)
    stats["checkedUtc"]=time.strftime("%Y-%m-%dT%H:%M:%SZ",time.gmtime())
    atomic(status,json.dumps(stats,indent=2).encode())
    print(json.dumps(stats))
    return 0 if stats["ok"] else 1


if __name__=="__main__":
    sys.exit(main())
