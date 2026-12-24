"""Makes LmuPark.duckdb.gz, an invented recording in the form in which LMU writes its own. Needs duckdb 1.4.0, the version in LMU's folder.

A track of 2600 m with five corners. The drive: out of the garage, six laps without a stop, and back into the garage. Every lap is a little
slower or thirstier than the one before. Two signals LMU does not have say how the car really turned: the running game would have shown that.
"""
import duckdb, gzip, json, math, os

LAP, POINTS, RATE = 2600.0, 2000, 20
STEP = LAP / POINTS
BENDS = [(0.12, 100, -95), (0.30, 90, 60), (0.42, 80, -80), (0.60, 140, -160), (0.82, 110, -85)]        # where, metres, degrees: positive to the left
curve = [0.0] * POINTS
for start, length, degrees in BENDS:
    first, count = int(start * POINTS), int(length / LAP * POINTS)
    ease, radius = max(1, count // 4), length / math.radians(degrees)
    for i in range(count): curve[(first + i) % POINTS] += min(1, min(i + 1, count - i) / ease) / radius
GRIP, BRAKES, PULL, TOP = 17.0, 14.0, 5.0, 72.0
speed = [min(TOP, math.sqrt(GRIP / abs(c)) if c else TOP) for c in curve]
for _ in range(2):
    for i in range(POINTS - 1, -1, -1): speed[i] = min(speed[i], math.sqrt(speed[(i + 1) % POINTS] ** 2 + 2 * BRAKES * STEP))
    for i in range(POINTS): speed[i] = min(speed[i], math.sqrt(speed[i - 1] ** 2 + 2 * PULL * STEP))
# The bends alone do not lead back to the start: the rest of the turn is spread over the whole lap, and the gap is closed bit by bit.
rest = (-math.tau - sum(curve) * STEP) / LAP
curve = [c + rest for c in curve]
heading, x, y, way = 0.0, 0.0, 0.0, []
for c in curve:
    way.append((x, y, heading))
    heading -= c * STEP
    x, y = x + math.sin(heading) * STEP, y + math.cos(heading) * STEP
way = [(px - x * i / POINTS, py - y * i / POINTS, h) for i, (px, py, h) in enumerate(way)]

def at(place): return way[int(place / STEP) % POINTS]

rows, laps, times, pits, gear = [], [], [], [], []
clock, driven, count, fuel = 100.0, 60.0, 1, 40.0
begun, lane, last_gear, wait = clock, True, None, 8.0
laps.append((clock, count)); times.append((clock, 0.0)); pits.append((clock, 1))
before_speed = 0.0
while driven < 8 * LAP - 80:
    place, lap = driven % LAP, int(driven // LAP) + 1
    in_lane = (lap == 1 and place < 200) or (lap == 8 and place > LAP - 260)
    if in_lane != lane:
        lane = in_lane
        pits.append((round(clock, 4), int(lane)))
    here = int(place / STEP) % POINTS
    now = 0.0 if wait > 0 else 16.0 if lane else speed[here] * (1 - 0.0006 * lap)
    push = 0.0 if wait > 0 or lane else (speed[(here + 6) % POINTS] ** 2 - speed[here] ** 2) / (12 * STEP)
    new_gear = 1 if now < 20 else 5 if now > 55 else 4 if now > 42 else 3
    if new_gear != last_gear: gear.append((round(clock, 4), new_gear)); last_gear = new_gear
    brake = min(1.0, max(0.0, -push / BRAKES))
    throttle = 1.0 if push > 0.4 or now >= TOP * 0.99 * (1 - 0.0006 * lap) else 0.0 if brake > 0 else 0.55
    rows.append((clock, driven, place, lap, now, push, fuel, curve[here], throttle, brake))
    wait -= 1 / RATE
    clock += 1 / RATE
    before, driven = driven, driven + now / RATE
    fuel -= now / RATE * (1.9 + 0.02 * lap) / LAP
    if driven // LAP > before // LAP:
        crossed = clock - (driven % LAP) / now
        count += 1
        laps.append((round(crossed, 2), count))
        times.append((round(crossed, 2), 0.0 if lap == 1 else crossed - begun))
        begun = crossed

target = 'LmuPark.duckdb'
if os.path.exists(target): os.remove(target)
db = duckdb.connect()
db.execute(f"attach '{target}' as drive (block_size 16384)")
db.execute("use drive")
channels, events = [], []

def channel(name, rate, unit, kind, value):
    data = [value(r) for r in rows[::RATE // rate]]
    db.execute(f'create table "{name}" (value {kind})')
    db.execute(f'insert into "{name}" values ' + ', '.join(f'({d!r})' for d in data))
    channels.append((name, rate, unit))

def event(name, unit, kind, data):
    db.execute(f'create table "{name}" (ts DOUBLE, value {kind})')
    db.executemany(f'insert into "{name}" values (?, ?)', data)
    events.append((name, unit))

channel('GPS Time', 20, 's', 'DOUBLE', lambda r: round(r[0], 6))
channel('Ground Speed', 20, 'km/h', 'FLOAT', lambda r: round(r[4] * 3.6, 2))
channel('Lap Dist', 10, 'm', 'FLOAT', lambda r: round(r[2], 2))
channel('Throttle Pos Unfiltered', 10, '%', 'FLOAT', lambda r: round(100 * r[8], 1))
channel('Brake Pos Unfiltered', 10, '%', 'FLOAT', lambda r: round(100 * r[9], 1))
channel('Steering Pos', 10, '%', 'FLOAT', lambda r: round(-1500 * r[7], 2))
channel('G Force Lat', 10, 'G', 'FLOAT', lambda r: round(-r[5] / 9.81, 3))      # up to version 1.4 the names of these two are swapped
channel('G Force Long', 10, 'G', 'FLOAT', lambda r: round(r[4] ** 2 * r[7] / 9.81, 3))
channel('GPS Latitude', 10, 'deg', 'FLOAT', lambda r: 60 + at(r[2])[1] / 111320)
channel('GPS Longitude', 10, 'deg', 'FLOAT', lambda r: at(r[2])[0] / 55660)
channel('Fuel Level', 5, 'L', 'FLOAT', lambda r: round(r[6], 3))
channel('Track Temperature', 1, 'C', 'FLOAT', lambda r: 30.0)
channel('Test Turning', 20, 'rad/s', 'FLOAT', lambda r: round(r[4] * r[7], 4))
channel('Test Heading', 20, 'rad', 'FLOAT', lambda r: round(at(r[2])[2], 4))
event('Lap', '', 'USMALLINT', laps)
event('Lap Time', 's', 'FLOAT', times)
event('In Pits', '', 'UTINYINT', pits)
event('Gear', '', 'TINYINT', gear)
event('Minimum Path Wetness', '%', 'FLOAT', [(100.0, 0.0)])
setting = lambda key, value, most, text: (key, {'key': key, 'value': value, 'minValue': 0, 'maxValue': most, 'stringValue': text, 'lastSavedStringValue': text, 'available': True, 'isFreeSetting': True, 'numChangesValue': 0})
setup = dict([setting('VM_STEER_LOCK', 7, 21, '540deg (18.5deg)'), setting('VM_FRONT_ANTISWAY', 3, 8, 'P3')] + [setting(f'WM_COMPOUND-W_{w}', 1, 4, '98% Medium') for w in ('FL', 'FR', 'RL', 'RR')])
about = [('Version', '1'), ('DriverName', 'Private Person'), ('SteamID', '76500000000000000'), ('RecordingTime', '2026-06-01T18_00_00Z'), ('SessionTime', '11:30:22'), ('SessionType', 'Practice'), ('TrackName', 'Little Park'),
         ('TrackLayout', 'Little Park'), ('WeatherConditions', 'Clear'), ('CarName', 'Test Team 2026 #7:LM'), ('CarClass', 'GT3'), ('CarSetup', json.dumps(setup))]
for table, columns, data in (('channelsList', 'channelName VARCHAR PRIMARY KEY, frequency INTEGER, unit VARCHAR', channels), ('eventsList', 'eventName VARCHAR PRIMARY KEY, unit VARCHAR', events), ('metadata', 'key VARCHAR PRIMARY KEY, value VARCHAR', about)):
    db.execute(f'create table "{table}" ({columns})')
    db.executemany(f'insert into "{table}" values ({", ".join("?" * len(data[0]))})', data)
db.execute("checkpoint drive")
db.execute("use memory")
db.execute("detach drive")
with open(target, 'rb') as plain, gzip.GzipFile(target + '.gz', 'wb', 9, mtime=0) as packed: packed.write(plain.read())
print(len(rows), 'rows', laps, times, pits, os.path.getsize(target), os.path.getsize(target + '.gz'))
