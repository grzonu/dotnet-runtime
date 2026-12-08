import re,glob,html,sys,statistics
S=sys.argv.pop(1)
def ns(x):
    v,u=x.replace(',','').split(); return float(v)*{'ns':1,'μs':1e3,'us':1e3,'ms':1e6,'s':1e9}[u]
def load(prefix):
    d={}
    for f in sorted(glob.glob(f'{S}/{prefix}-*-report-github.md')):
        for line in open(f):
            if line.startswith('|') and 'Method' not in line and '---' not in line:
                c=[html.unescape(x.strip()) for x in line.strip().strip('|').split('|')]
                d[c[0].strip("'")]=(ns(c[1]),c[-1])
    return d
runs={}
for f in glob.glob(f'{S}/*-report-github.md'):
    m=re.match(r'(.*?)-(run\w+)-',f.split('/')[-1]); runs.setdefault(m.group(1),set()).add(m.group(2))
variants=sys.argv[1:] or sorted(runs)
data={v:[load(f'{v}-{r}') for r in sorted(runs.get(v,[]))] for v in variants}
names=list(next(iter(data.values()))[0].keys())
def fmt(x): return f'{x/1000:.2f} us' if x>=10000 else f'{x:.1f} ns'
print(f"{'benchmark':58} " + ' '.join(f"{v+' (n='+str(len(data[v]))+')':>26}" for v in variants) + '   delta of medians')
for n in names:
    cols=[];meds=[]
    for v in variants:
        xs=[d[n][0] for d in data[v] if n in d]
        med=statistics.median(xs); meds.append(med)
        cols.append(f"{fmt(med):>11} [{fmt(min(xs))[:-3]}-{fmt(max(xs))[:-3]}]".rjust(26))
    print(f"{n[:58]:58} "+' '.join(cols)+f"   {meds[-1]/meds[0]*100-100:+6.1f}%")
