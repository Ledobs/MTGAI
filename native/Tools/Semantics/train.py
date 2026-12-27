"""Offline supervised training. No card database, names, deck lists or test fixtures."""
import os
os.environ["OPENBLAS_NUM_THREADS"] = "1"
import base64, sys, gzip
import json
from pathlib import Path
import numpy as np

rng = np.random.default_rng(391)
examples = []

# Annotate spans with their semantic roles. A role is contextual: e.g. copy
# can describe an event, an action, an object or a failed action.
def add(role, *phrases):
    for phrase in phrases:
        row = []
        for part in phrase.split():
            word, _, tag = part.partition("/")
            row.append((word, tag or role))
        examples.append(row)

for actor in ("you/Self", "an/Det opponent/Rival", "a/Det player/Anyone"):
    for intro in ("when", "whenever", "each time", "every time"):
        for action in ("cast", "casts"):
            for kind in ("a/Det", "a/Det creature/Type", "an/Det artifact/Type",
                         "an/Det instant/Type", "a/Det sorcery/Type", "a/Det noncreature/Type",
                         "an/Det instant/Type or/Union sorcery/Type", "an/Det enchantment/Type"):
                for extra in ("", " or/Union copy/Replica", " or/Union copies/Replica"):
                    add("Intro", f"{intro} {actor} {action}/Cast{extra} {kind} spell/Spell")
        for verb, tag, obj in (("draw","Draw","a/Det card/Card"),("discard","Discard","a/Det card/Card"),
                               ("gain","Gain","life/Life"),("lose","Loss","life/Life")):
            for v in (verb,verb+"s"):
                add("Intro",f"{intro} {actor} {v}/{tag} {obj}")
        for possessive in ("your/Own","their/Their","the/Det"):
            for time in ("each/Period turn/Turn","in/Period a/Period turn/Turn","this/Period turn/Turn"):
                for v,t,o in (("cast","Cast","spell/Spell"),("draw","Draw","card/Card")):
                    add("Intro",f"{intro} {actor} {v}/{t} {possessive} @/Ordinal {o} {time}")

for v,t,o in (("casting","Cast","spell/Spell"),("drawing","Draw","card/Card")):
    for intro in ("on","upon","when","whenever"):
        add("Intro",f"{intro} {v}/{t} a/Det {o}",f"{intro} {v}/{t} your/Own @/Ordinal {o} each/Period turn/Turn")
add("Intro","upon gaining/Gain life/Life","on losing/Loss life/Life","on discarding/Discard a/Det card/Card")
for thing in ("creature","artifact","enchantment","land","permanent"):
    for prefix in ("this/Source","another/Other","a/Det","an/Det"):
        for event in ("enters/Enter","enters/Enter the/Det battlefield/Field","comes/Enter into/Into play/Field",
                      "dies/Die","attacks/Attack"):
            for owner in ("","you/Controller control/Control","an/Det opponent/Enemy controls/Control"):
                add("Intro",f"whenever {prefix} {thing}/Type {owner} {event}")
        for owner in ("your/Own","an/Det opponent's/Enemy"):
            add("Intro",f"when {prefix} {thing}/Type enters/Enter under/Under {owner} control/Control")

for actor in ("","you/Self","each/Each opponent/Rival","your/Own opponent/Rival"):
    for verb,tag,obj in (("draw","Draw","card/Card"),("discard","Discard","card/Card"),
                         ("gain","Gain","life/Life"),("lose","Loss","life/Life"),("mill","Mill","card/Card")):
        for v in (verb,verb+"s"):
            add("",f"{actor} {v}/{tag} #/Amount {obj}", f"{actor} {v}/{tag} a/Det {obj}")
            if obj=="card/Card": add("",f"{actor} {v}/{tag} #/Amount cards/Card")
for v in ("mill","scry","surveil"):
    add("",f"{v}/{v.title()} #/Amount",f"you/Self {v}/{v.title()} #/Amount")
for obj in ("it/Ref","that/Ref spell/Spell","the/Det spell/Spell"):
    add("Copy",f"copy {obj}",f"duplicate {obj}",f"make a/Det copy of {obj}")
for obj in ("a/Det permanent/Permanent","a/Det player/Player","a/Det permanent/Permanent or/Union player/Player",
            "a/Det player/Player or/Union a/Det permanent/Permanent"):
    add("If",f"if it/Ref targets/Targets {obj}", f"if that/Ref spell/Spell targets/Targets {obj}",
        f"provided it/Ref targets/Targets {obj}", f"if it/Ref has/Has {obj} as/As a/Det target/Targets")
for v in ("choose","select","pick"):
    add("New",f"you/Self may/May {v}/Choose new targets/Targets for/For the/Det copy/Result",
        f"you/Self may/May {v}/Choose different targets/Targets for/For it/Ref")
add("Else","otherwise","if you/Self don't/Neg copy/Failed a/Det spell/Spell this/Way way/Way",
    "if you/Self do/Do not/Neg copy/Failed it/Ref","if no/Neg copy/Result is/Is made/Made")

if "--resources" in sys.argv:
    from resources import annotate
    examples.clear()
    annotate(add)

# Token classifier with a five-word receptive field. Shared feature vocabulary
# and model across all semantic roles. Holdouts live in the .NET test suite.
words = sorted({w for row in examples for w,_ in row})
roles = sorted({t for row in examples for _,t in row})
windows = {}
for row in examples:
    ids = [-1,-1]+[words.index(w) for w,_ in row]+[-1,-1]
    for i,(_,tag) in enumerate(row):
        key = tuple(ids[i:i+5])
        assert windows.setdefault(key,roles.index(tag)) == roles.index(tag), (row,key)
x = np.zeros((len(windows),len(words)*5),np.float32)
for i,window in enumerate(windows):
    for j,k in enumerate(window):
        if k>=0: x[i,j*len(words)+k] = 2 if j==2 else 1
y = np.array(list(windows.values()))
hidden = 64
def weights(a,b):
    return rng.normal(0,0.09,(a,b)).astype(np.float32)
a,b = weights(x.shape[1],hidden),weights(hidden,len(roles))
params = [a,b]
m,v = [[np.zeros_like(p) for p in params] for _ in range(2)]
step = 0
for epoch in range(95):
    for batch in np.array_split(rng.permutation(len(y)),max(1,len(y)//128)):
        step+=1
        sample=x[batch].copy()
        # Erase neighbours during training to tolerate reordered phrases.
        sample[(sample==1)&(rng.random(sample.shape)<.17)] = 0
        h = np.tanh(sample@a)
        logits = h@b
        prob = np.exp(logits-logits.max(axis=1,keepdims=True))
        prob /= prob.sum(axis=1,keepdims=True)
        prob[np.arange(len(batch)),y[batch]] -= 1
        grads = [sample.T@((prob@b.T)*(1-h*h)),h.T@prob]
        for p,grad,avg,var in zip(params,grads,m,v):
            avg[:]=.9*avg+.1*grad
            var[:]=.999*var+.001*grad**2
            p-=.012*(avg/(1-.9**step))/(np.sqrt(var/(1-.999**step))+1e-8)
score = ((np.tanh(x@a)@b).argmax(axis=1)==y).mean()
print(len(examples),"spans",len(y),"contexts",score,"training accuracy")
assert score>.995
model = dict(Words=words,Roles=roles,Hidden=hidden,A=a.flatten().tolist(),B=b.flatten().tolist())
files = [arg for arg in sys.argv[1:] if arg != "--resources"]
default = "resources-v1.b64" if "--resources" in sys.argv else "mtg-v1.b64"
out = Path(files[0]) if files else Path(__file__).resolve().parents[2]/"Domain"/"Semantics"/default
out.parent.mkdir(exist_ok=True)
out.write_bytes(base64.b64encode(gzip.compress(json.dumps(model,separators=(",",":")).encode(),mtime=0)))
