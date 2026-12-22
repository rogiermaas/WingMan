"""Compare speed from timestamped own positions with the same aircraft's GS.
Print aggregate metrics only. No simulator connection or write access required.
"""
import json
import math
import statistics
import sys
from collections import Counter, deque
from datetime import datetime

window = deque(maxlen=12)
errors = {n: [] for n in (3, 5, 8, 12)}
spans = {n: [] for n in errors}
samples = Counter()
exceptions = Counter()
sizes = Counter()
intervals = []
direct = []
frozen = 0
flight_ok = False

def velocity(points):
    t0, lat0, lon0, _ = points[0]
    mean = sum(t-t0 for t, *_ in points)/len(points)
    xx = north = east = 0
    for t, lat, lon, _ in points:
        dt = t-t0-mean
        xx += dt*dt
        north += dt*(lat-lat0)
        east += dt*((lon-lon0+math.pi) % (2*math.pi)-math.pi)*math.cos(lat0)
    return 3440.065*3600*math.hypot(north,east)/xx

with open(sys.argv[1], 'rb') as log:
    for line in log:
        try:
            event = json.loads(line)
        except (ValueError, UnicodeError):
            continue
        kind = event['kind']
        samples[kind] += 1
        sizes[kind] += len(line)
        d = event.get('data')
        if kind == 'simconnect_exception':
            exceptions[(d['code'], d.get('operation')=='PMDG request telemetry')] += 1
        if kind == 'flight_telemetry':
            flight_ok = d['SimRate'] == 1 and d['OnGround'] == 0
        if kind != 'own_telemetry':
            continue
        pos = d['Position']
        t = datetime.fromisoformat(d['ReceivedAt']).timestamp()
        speed = d['GroundSpeedKnots']
        if not flight_ok or not pos['IsValid'] or not 100 <= speed <= 600:
            window.clear()
            continue
        if window and not .04 <= t-window[-1][0] <= .25:
            window.clear()
        if window:
            intervals.append(t-window[-1][0])
        window.append((t, math.radians(pos['Latitude']), math.radians(pos['Longitude']), speed))
        if len(window)<12 or max(p[3] for p in window)-min(p[3] for p in window)>2:
            continue
        points = list(window)
        if any(a[1:3]==b[1:3] for a,b in zip(points,points[1:])):
            frozen += 1
            continue
        direct.append(abs(points[-1][3]-points[-2][3]))
        for n in errors:
            errors[n].append(abs(velocity(points[-n:])-speed))
            spans[n].append(t-points[-n][0])

print('Own samples',samples['own_telemetry'],'PMDG exception 25',exceptions[25, True])
print('Log bytes',sum(sizes.values()),'Own and AP bytes',sizes['own_telemetry']+sizes['standard_ap_telemetry'])
if direct:
    print('Compared',len(direct),'windows. Repeated positions excluded',frozen,'Median interval ms',round(1000*statistics.median(intervals),1))
    print('Absolute difference from instantaneous GS in kt. Median and 95th percentile.')
    for n, values in errors.items():
        print(n, 'samples',round(statistics.median(spans[n]),3),'s',round(statistics.median(values),2),
              round(statistics.quantiles(values,n=100)[94],2) if len(values)>1 else '-')
