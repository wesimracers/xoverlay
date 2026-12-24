set -o pipefail
mkdir -p out
cat > /tmp/mut.py <<'EOF_MUT'
"""Takes one rule out at a time and looks whether a test notices."""
import subprocess,os,sys
W=os.getcwd()+'/'
F,L,P='FieldScout.cs','FieldScout.Learned.cs','TrafficPrices.cs'
M=[
('a stretch is never forgotten',F,'Frame.SessionTime - EchoOf(part, 0).At < Forgotten','true'),
('what joins a stretch is news of its own',F,'double.MinNumber(double.MinNumber(_slipperySince[part], _slipperySince[next]), Race.Now)','Race.Now'),
('old echoes do not hold a stretch',F,'var least = IsNoticed(part) ? FewestCars : 0;','var least = 0;'),
('with fewer than 20 cars a stretch ends',F,'_enoughCars || IsNoticed(part) ? _level','_enoughCars ? _level'),
('a stretch that has just ended is news again',F,'(double.NaN, EchoOf(part, 2).At, float.NaN);','(double.NaN, EchoOf(part, 2).At, _level[part]);'),
('laps on wets are dry laps',F,' && !runner.OnWets)',')'),
('the raw tyre number counts',F,'Race.Tyres.Kind(car) is not TyreKind.Unknown and var tyres ? tyres : TyreMark.KindOf(sample.Tyre)','TyreMark.KindOf(sample.Tyre)'),
('fewer than 20 cars are enough',F,'CarsOnTrack = 20','CarsOnTrack = 5'),
('every car of a train counts',F,'var first = at - _through[part] >= FreeRoad;','var first = true;'),
('a stretch never ends by normal cars',F,'(!IsOver(part) && ','(true && '),
('one part is enough',F,'Slow(part) > SlowerBy && Slow(next) > SlowerBy','Slow(part) > SlowerBy'),
('four slow cars not needed',F,'SlowCars(next, SlowerBy)) >= FewestCars;','SlowCars(next, SlowerBy)) >= 1;'),
('echoes from before the end count again',F,' && at >= _countFrom[part]',''),
('caution keeps it',F,'if (quiet) LoseSight();\n        else LookAtTheField();','LookAtTheField();'),
('rain everywhere not noticed',F,'float.MaxNumber(_lately, _middle)','_middle'),
('borders: a hair before is on it',F,'return place < part / (float)Parts ? part - 1 : part;','return part;'),
('local yellow ignored',F,'if ((danger & TrackFlags.Yellow) != 0) MarkYellow();',''),
('standing cars are no hazard',F,'if (runner.Stands && !pits)','if (false && !pits)'),
('qualifying too',F,'part < Parts && Race.Session.IsRace; part++','part < Parts; part++'),
('the driver is somebody else every evening',L,'one == other || (one % Numbers == Frame.MaxCars && other % Numbers == Frame.MaxCars)','one == other'),
('three cars not needed',L,'if (cars >= 3)','if (cars >= 1)'),
('not four times the average',L,'Math.Max(4, 4 * 2 * Near','Math.Max(4, 0 * 2 * Near'),
('one car counts without end',L,'MomentsOfOneCar = 3','MomentsOfOneCar = 99'),
('restart counts twice',L,'sameSession ? document.Sessions - 1 : document.Sessions','document.Sessions'),
('slow laps before a pass count',P,' || IsSlow(step - before - PartsCompared, step - before)',''),
('slow laps after a pass count',P,' && !IsSlow(after + 1, _step)',''),
('a part of two passes is charged twice',P,'if (_shared[Slot(part)] == 0 && part < _step)','if (part < _step)'),
('what the last part cost is lost',P,'if (_shared[slot] > 0) Charge(slot);','if (_shared[slot] > 0 && pass.Part != FieldScout.Parts - 1) Charge(slot);'),
('a lap never ends',P,'if (pass.Part == FieldScout.Parts - 1) ThisLap = 0;',''),
('no price where nobody can measure',P,'ThisLap += table.Guess(place);',''),
('losses not shared',P,' * meeting.Weight / _shared[Slot(part)]',''),
('no loss before the pass',P,'PartsBefore = 3','PartsBefore = 0'),
('nine passes are enough',P,'FewestPasses = 10','FewestPasses = 1'),
('own class is traffic',P,'one.ClassId != other.ClassId &&',''),
('rain is traffic',P,'usual * (1 + fieldSlower)','usual'),
('slow is judged also where there was traffic',P,'if (_shared[Slot(part)] == 0) best = float.MinNumber(best, _slower[Slot(part)]);','best = float.MinNumber(best, _slower[Slot(part)]);'),
('a gap in the times is no break',P,'if (pass.From != _until)','if (pass.From > 1e9)'),
('wet and dry are one list',P,'private bool IsWet => Frame.Weather.Wetness >= 3;','private bool IsWet => false;'),
]
D=W+'src/Wsr.Core/Race/'
whole={g:open(D+g).read() for g in (F,L,P)}
sel=[int(x) for x in sys.argv[1:]]
for n,(name,f,a,b) in enumerate(M):
    if sel and n not in sel: continue
    for g in whole: open(D+g,'w').write(whole[g])
    if whole[f].count(a)<1: print(n,name,'PATTERN MISSING',flush=True); continue
    open(D+f,'w').write(whole[f].replace(a,b))
    r=subprocess.run(['dotnet','build','tests/Wsr.Core.Tests','-c','Release','-v','q','-p:RunAnalyzers=false'],capture_output=True,text=True)
    if ' 0 Error' not in r.stdout: print(n,name,'BUILD',[l for l in r.stdout.split('\n') if 'error' in l][:1],flush=True); continue
    r=subprocess.run(['dotnet','test','tests/Wsr.Core.Tests','-c','Release','--no-build','--nologo','--filter','FullyQualifiedName~Scout'],capture_output=True,text=True)
    if '--show' in os.environ.get('SHOW',''): print(r.stdout[-1500:],r.stderr[-500:])
    bad=sorted({l.split(']')[1].split('[FAIL')[0].strip().split('.')[-1].split('(')[0] for l in (r.stdout+r.stderr).split('\n') if '[FAIL]' in l})
    print(n,'caught    ' if bad else 'NOT CAUGHT',name,'by',bad[:3],flush=True)
EOF_MUT
SHOW= python3 /tmp/mut.py 20 27 29 30 31 35 36 37
