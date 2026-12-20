"""Static plates for the quote experiment. Read raw observations, never a hand-edited summary."""
from html import escape
import json
from math import ceil, log10
from pathlib import Path
from statistics import median, mean
import sys
from reduce import tables

source, dest = map(Path, sys.argv[1:3])
dest.mkdir(exist_ok=True, parents=True)
only = sys.argv[3:]
totals, bins, resources, data = tables(source)
W = 460
style = """
svg{--paper:#fff;--ink:#17151e;--soft:#565161;--line:#d5d0dd;--violet:#6d08d1;--sea:#006c6e;--rose:#ad3658;--wash:#f6f1fd}
@media(prefers-color-scheme:dark){
svg{--paper:#16141e;--ink:#faf8ff;--soft:#c7c1d5;--line:#484353;--violet:#cdabff;--sea:#69e0d1;--rose:#ff9daf;--wash:#302540}}
text{font-family:Geist,Arial,sans-serif;font-variant-numeric:tabular-nums}
"""
marks = []
colors = ["violet","sea","rose","ink"]


def text(x,y,value,size=17,anchor="start",color="ink",weight=450):
    marks.append(f'<text x="{x}" y="{y}" text-anchor="{anchor}" fill="var(--{color})" font-size="{size}" font-weight="{weight}">{escape(str(value))}</text>')


def rect(x,y,w,h,color):
    marks.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="var(--{color})"/>')


def line(x,y,end,bottom,c="line",w=1):
    marks.append(f'<line x1="{x}" y1="{y}" x2="{end}" y2="{bottom}" stroke="var(--{c})" stroke-width="{w}"/>')


def rows(case, series="follow", table=totals):
    return [r for r in table if r["case"] == case and r["series"] == series]


def begin(title, sub):
    marks.clear()
    text(18,31,title,21,weight=700)
    text(18,57,sub,16,color="soft")


def save(name,y,keys,note):
    if only and name not in only:
        return
    selected = [d for (s,c,b),d in data.items() if (s,c) in keys]
    info = json.loads((source / keys[0][0] / "machine.json").read_text())
    n = sum(len(d["requests"]) for d in selected)
    probes = sum(len(d["readings"]) for d in selected)
    desc = dict(cases=keys, machine={s:json.loads((source / s / "machine.json").read_text())
                                    for s in sorted({s for s,c in keys})},
                inputs=[f'results/{s}/{b}-{c}.json' for s,c,b in data if (s,c) in keys],
                conditions="Shared host. SQL delay 25 ms, 100 ms in [2,3) s for pulse cases. Times relative to reset.",
                configurations=[d["policy"] for d in selected if d["block"]==1],
                observations=probes, requests=n, trials=len(selected), limitation=note)
    line(18,y,442,y)
    text(18,y+23,note,15,color="soft")
    text(18,y+46,f'{len(selected)} runs  /  {n:,} requests  /  results/raw + follow' if len(set(s for s,c in keys))>1
         else f'{len(selected)} runs  /  {n:,} requests  /  results/{keys[0][0]}',15,color="soft")
    text(18,y+68,f'{info["model"].split(" with")[0]}   ·   .NET {info["runtimes"][-1].split()[-1]}   ·   Node {info["node"]}' ,15,color="soft")
    h = y + 84
    svg = (f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{h}" viewBox="0 0 {W} {h}" role="img">'
           f'<title>{name.replace("-"," ").title()}</title><desc>{escape(json.dumps(desc,sort_keys=True))}</desc>'
           f'<style>{style}</style><rect width="100%" height="100%" fill="var(--paper)"/>'
           + "\n".join(marks) + '</svg>\n')
    (dest / (name+".svg")).write_text(svg)


def timeline(y, label, tracks, top, tags, ticks, pulse=True):
    text(18,y,label,17,weight=650)
    left, right, base = 54, 435, y+141
    step = (right-left)/len(ticks)
    if pulse:
        rect(left+step*2,y+26,step,115,"wash")
    for v in [0,top/2,top]:
        yp = base-v*115/top
        line(left,yp,right,yp)
        text(45,yp+5,f"{v:g}",15,"end","soft")
    for j,t in enumerate(ticks):
        text(left+(j+.5)*step,base+22,t,15,"middle","soft")
    for i,series in enumerate(tracks):
        c = colors[i]
        points = []
        for j,values in enumerate(series):
            x = left+(j+.5)*step + (i-(len(tracks)-1)/2)*5
            to_y = lambda v: round(base-115*v/top,2)
            v = to_y(median(values))
            line(x,to_y(min(values)),x,to_y(max(values)),c,2)
            points.append(f"{x},{v}")
            if i == 0:
                marks.append(f'<circle cx="{x}" cy="{v}" r="4" fill="var(--{c})"/>')
            elif i == 1:
                rect(x-3.5,v-3.5,7,7,c)
            elif i == 2:
                marks.append(f'<path d="M{x} {v-5}l5 9h-10Z" fill="var(--{c})"/>')
            else:
                marks.append(f'<path d="M{x} {v-5}l5 5 -5 5 -5 -5Z" fill="var(--{c})"/>')
        dash = ['',' stroke-dasharray="6 4"',' stroke-dasharray="2 3"',' stroke-dasharray="8 3 2 3"'][i]
        marks.append(f'<polyline points="{" ".join(points)}" fill="none" stroke="var(--{c})" stroke-width="2.3"{dash}/>')
        x = 20 + i*424/len(tracks)
        text(x,base+47,["● ","■ ","▲ ","◆ "][i]+tags[i],16,color=c,weight=600)
    return y+222


def bins_for(c,k,s="follow"):
    return [[v[k] for v in rows(c,s,bins) if v["second"]==i] for i in range(7)]


def keys(*names, s="follow"):
    return [(s,c) for c in names]


def ceiling(values,step):
    return max(1,ceil(max(values)/step))*step


def plate(name,title,subtitle,charts,source_keys,foot):
    begin(title,subtitle)
    y = 93
    for label, series, limit, tags in charts:
        high = limit or ceiling([v for track in series for point in track for v in point],20)
        y = timeline(y,label,series,high,tags,list(range(7)))
    save(name,y-10,source_keys,foot)


compare = ["retry","once","rescue"]
plate("aftermath","09   When the slowdown ends","120 ms   /   90 arrivals per second   /   pulse in bin 2",[
    ("Successful arrivals per second",[bins_for(c,"good") for c in compare],90,["Retry","Once","Rescue"]),
    ("Ready messages, mean per second",[bins_for(c,"ready") for c in compare],None,["Retry","Once","Rescue"])],
    keys(*compare),"Median and range by start second. Rescue at 5 s.")
plate("balance","02   Work entering and leaving","Retry   /   120 ms   /   4 connections   /   seconds",[
    ("Attempts per second",[bins_for("retry",k) for k in ("issued","completed","retries")],None,["Sent","Finished","Repeats"]),
    ("Mean concurrent SQL calls",[bins_for(c,"active") for c in ("retry","once")],4,["Retry","Once"])],
    keys("retry","once"),"Median and range. Probes can miss short peaks.")
plate("tail","03   What a timeout hides","Retry   /   120 ms per attempt   /   arrival second",[
    ("Client elapsed time, ms",[bins_for("retry",k) for k in ("p50","p95","p99","p999")],None,["P50","P95","P99","P99.9"]),
    ("Client elapsed time, ms  /  55 ms budget",[bins_for("retry",k,"raw") for k in ("p50","p95","p99","p999")],None,["P50","P95","P99","P99.9"])],
    keys("retry")+keys("retry",s="raw"),"Median and range. P99 and P99.9 both pick rank 90.")
plate("admission","05   Fast failure has a cost","120 ms   /   90 arrivals per second   /   pulse in bin 2",[
    (label,[bins_for(c,k) for k in ("good","timeout","rejected")],90,["Success","Timeout","Refusal"])
    for c,label in [("breaker","Breaker  /  outcomes per second"),("bounded","Bound of 8  /  outcomes per second")]],
    keys("breaker","bounded"),"Median and range. Refusals include open or shed.")
users = ["users2","users4","users8","users16"]
begin("01 + 08   More clients, fewer quotes","Closed load   /   one attempt   /   55 ms   /   no pulse")
tracks = [[[r[k] for r in rows(c,"raw")] for c in users] for k in ("throughput","goodput")]
y = timeline(94,"Responses per second by concurrent users",tracks,
             ceiling([v for track in tracks for point in track for v in point],50),
             ["All outcomes","Useful quotes"],[2,4,8,16],False)
save("clients",y-10,keys(*users,s="raw"),"Median and range over 3 s plus outstanding replies.")

def matrix(name,title,sub,groups,cols,foot):
    begin(title,sub)
    y = 93
    for j,(label,_,_) in enumerate(cols):
        text(165+j*110,y,label,15,"middle","soft",600)
    for i,(label,s,c) in enumerate(groups):
        y += 52
        if i%2 == 0:
            rect(12,y-32,436,51,"wash")
        text(19,y-2,label,16,weight=600)
        for j,(_,k,precision) in enumerate(cols):
            x = 165 + j*110
            values = [r[k] for r in rows(c,s)]
            f = lambda n: f"{n:.{precision}f}"
            text(x,y-8,f(median(values)),18,"middle",colors[j],700)
            text(x,y+11,f(min(values))+"–"+f(max(values)),14,"middle","soft")
    save(name,y+28,[(s,c) for _,s,c in groups],foot)


matrix("cache","04   One cold key","150 ms   /   delete at 2 s   /   630 requests per run",
       [("Separate","raw","stampede"),("Shared","raw","shared")],
       [("Hits","hits",0),("Misses","misses",0),("SQL calls","sql",0)],
       "Median and range. Joined callers count as misses.")
matrix("pools","07   The price of a larger pool","55 ms   /   3 attempts   /   90 arrivals per second",
       [(str(n)+" slots","raw",case) for n,case in [(2,"small"),(4,"retry"),(8,"large")]],
       [("Wait ms","pool_wait_ms",1),("Peak ready","peak_ready",0),("Useful","good",0)],
       "Run means for wait. Peak from probes. Median, range.")
matrix("cost","10   Who paid for stale work?","120 ms   /   630 arrivals per run   /   includes drain",
       [(c.title(),"follow",c) for c in ("steady","retry","once","rescue","breaker","bounded","controlled")],
       [("Calls / req","amplification",2),("Lost slot s","wasted_s",1),("Drain s","drain_s",2)],
       "Median and range. Lost slot time excludes pool wait.")
matrix("budget","03   How much time did we buy?","3 attempts   /   90 arrivals per second   /   4 slots",
       [("55 ms","raw","retry"),("120 ms","follow","retry"),("180 ms","raw","long")],
       [("Pre OK","pre",0),("Repeats","retries",0),("Post OK","post_pulse",0)],
       "Median and range. Pre and post offer 180 and 360.")

policies = ["steady","retry","once","rescue","breaker","bounded","controlled","large"]
begin("09 + 10   Where service returned","120 ms   /   median useful arrivals out of 90 per bin")
for t in range(7):
    text(138+46*t,95,str(t)+" s",15,"middle","soft",650)
for i,c in enumerate(policies):
    y = 105+i*42
    text(16,y+25,c.title(),16,weight=600)
    for j,values in enumerate(bins_for(c,"good")):
        v = median(values)
        x = 116+46*j
        marks.append(f'<rect x="{x}" y="{y}" width="44" height="40" fill="#ffffff"/>')
        marks.append(f'<rect x="{x}" y="{y}" width="44" height="40" fill="#6d08d1" opacity="{0.04+.96*v/90:.3f}"/>')
        if v >= 52:
            marks.append(f'<text x="{x+22}" y="{y+26}" text-anchor="middle" fill="#fff" font-size="17">{v}</text>')
        else:
            marks.append(f'<text x="{x+22}" y="{y+26}" text-anchor="middle" fill="#10091e" font-size="17">{v}</text>')
text(18,469,"Pulse in bin 2 except steady. Rescue in bin 5.",16)
text(18,499,"Recovery (s)",17,weight=600)
for j in range(3):
    text(200+j*94,499,"Block "+str(j+1),15,"middle","soft",600)
for i,c in enumerate(policies[1:]):
    y = 529+i*25
    text(18,y,c.title(),16)
    for j,r in enumerate(rows(c)):
        text(200+j*94,y,"n/a" if r["recovery_s"] is None else str(r["recovery_s"]),16,"middle","violet",600)
save("return",697,keys(*policies),"n/a means no pair of bins with at least 81 successes.")

begin("06   The queue after admission stops","Retry   /   120 ms   /   ready messages by block")
samples = [data["follow","retry",b]["readings"] for b in (1,2,3)]
hi = ceiling([s[2] for trial in samples for s in trial],100)
end = ceil(max(trial[-1][0] for trial in samples)/1000)
x = lambda t: 55+375*t/end
y = lambda n: 300-208*n/hi
rect(x(2),92,x(3)-x(2),208,"wash")
for v in [0,hi//2,hi]:
    line(55,y(v),430,y(v))
    text(46,y(v)+5,v,15,"end","soft")
line(x(7),90,x(7),300,"ink",1.4)
text(x(7),83,"Stop",15,"middle",weight=600)
for v in range(0,end+1,2):
    text(x(v),323,v,15,"middle","soft")
for i,trial in enumerate(samples):
    pts = " ".join(f"{x(s[0]/1000):.2f},{y(s[2]):.2f}" for s in trial)
    dash = ["none","8 4","2 3"][i]
    marks.append(f'<polyline points="{pts}" fill="none" stroke="var(--{colors[i]})" stroke-width="2.4" stroke-dasharray="{dash}"/>')
    text(20+145*i,355,["1  Solid","2  Dashed","3  Dotted"][i],16,color=colors[i],weight=600)
save("drain",376,keys("retry"),f"{sum(map(len,samples))} probes. Time in seconds. In flight excluded.")

begin("02   How often did the client wait?","120 ms   /   share above latency   /   log scale")
series = ["retry","once","controlled"]
xs = {c:[q[7]-q[6] for b in (1,2,3) for q in data["follow",c,b]["requests"]] for c in series}
right = ceiling([v for vs in xs.values() for v in vs],100)
x = lambda v: round(71+357*v/right,2)
y = lambda p: round(90-56*log10(p),2)
for i in range(5):
    v = 10**(-i)
    line(71,y(v),428,y(v))
    text(63,y(v)+5,f"{v:g}",14,"end","soft")
for v in range(0,right+1,100):
    text(x(v),338,v,15,"middle","soft")
for i,c in enumerate(series):
    pts = [f"M71 90"]
    vs = sorted(xs[c])
    for j,v in enumerate(vs):
        pts.append(f"H{x(v)}")
        if j+1 < len(vs):
            pts.append(f"V{y((len(vs)-j-1)/len(vs))}")
    dash = ["none","8 4","2 3"][i]
    marks.append(f'<path d="{" ".join(pts)}" fill="none" stroke="var(--{colors[i]})" stroke-width="2.5" stroke-dasharray="{dash}"/>')
    text(20+i*136,372,["Retry ━","Once ┅","Controlled ···"][i],16,color=colors[i],weight=600)
save("ccdf",393,keys(*series),"Elapsed ms. Pooled trials. Zero tail omitted on log axis.")

begin("06   Who stayed busy?","Retry   /   120 ms   /   start through final drain")
for j,label in enumerate(["Mean cores","Peak MiB"]):
    text(190+j*167,92,label,16,"middle","soft",600)
for i,c in enumerate(["gateway","worker","db","broker","cache","driver"]):
    y = 135+i*56
    text(16,y,["Node","ASP.NET","Postgres","RabbitMQ","Redis","Python"][i],16,weight=600)
    for j,(k,digits) in enumerate([("cores",3),("peak_mib",1)]):
        vs = [r[k] for r in rows("retry","follow",resources) if r["service"]==c]
        high = max(r[k] for r in rows("retry","follow",resources))
        x = 120+j*167
        rect(x,y-20,139,6,"line")
        rect(x,y-20,139*median(vs)/high,6,colors[j])
        text(x+69,y+7,f"{median(vs):.{digits}f}",17,"middle",colors[j],650)
        text(x+69,y+25,f"{min(vs):.{digits}f}–{max(vs):.{digits}f}",14,"middle","soft")
save("services",453,keys("retry"),"Median and range. Process RSS or container charge.")
plate("pressure","07   When all slots were busy","120 ms   /   share of probes at the pool limit",[
    ("Full pool, by second", [bins_for(c,"full") for c in ("retry","large","once")],1,["4 slots","8 slots","4 once"]),
    ("Useful arrivals per second",[bins_for(c,"good") for c in ("retry","large","once")],90,["4 slots","8 slots","4 once"])],
    keys("retry","large","once"),"Median and range. Sampled occupancy misses gaps.")

begin("06   Where one attempt waited","120 ms   /   mean milliseconds per delivery")
groups = ["retry","once","bounded"]
parts = []
for c in groups:
    each = []
    for b in (1,2,3):
        a = data["follow",c,b]["attempts"]
        each.append([mean(f(x) for x in a) for f in (
            lambda x:x[3]-x[2],lambda x:x[5],lambda x:x[6],lambda x:x[7]-x[3]-x[5]-x[6])])
    parts.append(each)
labels = ["In queue","Pool wait","SQL hold","Other"]
for i,part in enumerate(parts):
    top = 94+i*116
    text(18,top,groups[i].title(),17,weight=650)
    for j,values in enumerate(zip(*part)):
        x = 70+j*106
        text(x,top+24,labels[j],15,"middle","soft")
        text(x,top+46,f"{median(values):.1f}",18,"middle",colors[j],700)
        text(x,top+66,f"{min(values):.1f}–{max(values):.1f}",14,"middle","soft")
        for idx,v in enumerate(values):
            rect(x-42,top+72+idx*5,84*v/max(max(t[j] for t in group) for group in parts),3,colors[j])
save("stages",437,keys(*groups),"Median and range. Each column has its own scale.")
if set(only)-{p.stem for p in dest.glob("*.svg")}:
    raise SystemExit("Unknown plate")
