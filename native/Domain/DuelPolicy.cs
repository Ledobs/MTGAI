using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

// Same features and scoring for both seats. Only the training process samples
// moves and collects the score-function gradient. No card names or deck IDs.
public sealed class DuelPolicy
{
    public static readonly string[] Features=["mana","fixing","untapped","ramp","body","evasion",
        "draw","removal","commander","tokens","triggerNow","futureEnabler","pressure","drain","defend","finish","attack","risk","lethalAttack",
        "pathLength","payoffPath","lossLoop","linksInHand","libraryPair","goalMet","incomingTrigger",
        "goalProgress","thresholdReachable","engineStarter","completesLoop","repeatedPayoff"];
    // Autojeu · seed 71207, 369 parties décisives. See Tools/SelfPlay.
    public static double[] Previous()=>[0.0000000000,0.1514510252,0.1208146196,-0.1542976544,0.0078989239,-0.0537099250,0.0091457571,-0.0073890275,-0.0051137696,0.0388393127,-0.0304307776,0.0098272651,-0.0340401261,0.0034904431,0.0029929853,0.0000000000,-0.1612095746,-0.1480903534,0.0038632264,0,0,0,0,0,0,0,0,0,0,0,0];
    // Continue from Previous on Moxfield, then update only graph features in Focus.
    public static double[] Version25()=>[
        0,0.428816209348,-0.102824955776,-0.020831791375,-0.076751090375,-0.153960351645,
        0.039177225953,0.000287932792,0.015943710418,0.017176821775,-0.013925763071,-0.145704307992,
        -0.071438250364,-0.007191472833,-0.006424367905,0.000000000000,-0.234583637409,-0.227825670756,
        0.007452315704,-0.024929674465,-0.023737618478,0.118592910635,-0.869293438755,-0.001597963290,
        0.000000000000,0.029130036321,0,0,0,0,0];
    // Stratified Moxfield and resource objectives, episode seed 73110.
    public static DuelPolicy Trained()=>new([
        0.000000000000,0.481028198155,-0.126093953801,-0.037778543658,-0.058328825627,-0.162124799715,
        0.010570798644,0.011053323816,0.017982861791,0.045450734977,-0.017836802143,-0.131237535639,
        -0.068914705814,-0.004122207728,0.008616382674,0.000000000000,0.081269093190,-0.254212388516,
        0.008494693165,-0.060558267760,-0.089451987399,0.114849903619,-0.330102861809,-0.001597963290,
        -0.003008280064,-0.083910996658,0.036772253035,0.020168504647,-0.050353815003,0.001605351375,
        0.011505137772]);
    readonly double[] weights;
    readonly Random? explore;
    public double[] Gradient {get;}=new double[Features.Length];
    public int LinkedChoices {get;private set;}
    public int Changed {get;private set;}
    public int Decisions {get;private set;}
    public DuelPolicy(IEnumerable<double> coefficients,int? seed=null)
    {
        weights=coefficients.ToArray();
        if(weights.Length!=Features.Length || weights.Any(x=>!double.IsFinite(x) || Math.Abs(x)>3))
            throw new ArgumentException("Invalid policy.");
        explore=seed.HasValue?new Random(seed.Value):null;
    }
    internal double Score(double[] x)
    {
        double sum=0;
        for(int j=0;j<x.Length;j++) sum+=weights[j]*x[j];
        return sum;
    }
    internal int Choose(double[][] x,double[] prior)
    {
        if(x.Length==1) return 0;
        Decisions++;
        if(x.Any(f=>f[19]>0 || f[22]>0 || f[23]>0 || f[25]>0 || f[26]>0 || f[28]>0 || f[29]>0)) LinkedChoices++;
        var logits=x.Select((v,i)=>prior[i]+Score(v)).ToArray();
        double max=logits.Max();
        if(explore==null)
        {
            int best=Array.IndexOf(logits,max);
            if(best!=Array.IndexOf(prior,prior.Max())) Changed++;
            return best;
        }
        var p=logits.Select(z=>Math.Exp(z-max)).ToArray();
        double sum=p.Sum(),r=explore.NextDouble()*sum;
        int chosen=0;
        while(chosen+1<p.Length && (r-=p[chosen])>0) chosen++;
        for(int j=0;j<Gradient.Length;j++)
        {
            double expected=0;
            for(int i=0;i<p.Length;i++) expected+=p[i]*x[i][j]/sum;
            Gradient[j]+=x[chosen][j]-expected;
        }
        return chosen;
    }
}

public sealed partial class TrainingMatch
{
    DuelPolicy? firstPolicy,secondPolicy;
    double? commanderShare,firstShare;
    public double CommanderShare=>commanderShare??=Life==40?VictoryModel.CommanderShare(Opponent,index):0;
    TrainingAgent.Profile? trainingProfile;
    public bool Simulation=>firstPolicy!=null;
    public int SimulatedDrawSteps {get;private set;}
    public int SimulatedResolutions {get;private set;}
    public void StartSelfPlay(DuelPolicy first,DuelPolicy second)
    {
        if(Step!=DuelStep.Opening || Simulation || LanguageOpponent || Assisted || first==second)
            throw new InvalidOperationException("Use a fresh duel and independent seats.");
        firstPolicy=first;secondPolicy=second;
        trainingProfile=TrainingAgent.Study(player,index);
        while(You.Mulligans<3 && RedrawSeat(You,trainingProfile)) Redraw();
        while(Owed>0)
        {
            var cut=You.In(Hand).OrderByDescending(c=>IsLand(c)?You.In(Hand).Count(IsLand)>3?99:-1:Rules(c)?.Value).First();
            Bottom(cut);
        }
    }

    double[] FeaturesFor(PracticeTable side,TrainingAgent.Line play)
    {
        var enemy=Side(side!=You);
        var c=PlayableBy(side,play.Card)!;
        var r=Rules(c)!;
        var x=Links(side,c);
        var board=side.In(Field);
        if(IsLand(c))
        {
            x[0]=1;
            var colors=string.Concat(board.Select(p=>Mana(side,p)));
            var need=string.Concat(side.In(Hand).Concat(side.In(Command)).Select(p=>Rules(p)?.Cost));
            x[1]=Math.Min(3,r.Produces.Count(k=>need.Contains(k) && !colors.Contains(k)));
            x[2]=EntersTapped(side,c,record:false)?0:1;
            return x;
        }
        var plans=Abilities(c).Select(i=>i.Plan).OfType<OraclePlan>().ToArray();
        var steps=plans.SelectMany(p=>p.Steps).ToArray();
        bool produces(EffectKind k)=>steps.Any(e=>e.Kind==k);
        bool evokes(Signal s)=>s switch {
            Signal.Cast=>true,Signal.Enter=>!r.Spell || produces(EffectKind.Create),
            Signal.Draw=>produces(EffectKind.Draw),Signal.Gain=>produces(EffectKind.Gain),
            Signal.Die=>produces(EffectKind.Destroy) || play.Sacrifice!=null,
            Signal.Sacrifice=>play.Sacrifice!=null,Signal.Discard=>produces(EffectKind.Discard),_=>false};
        x[3]=Can(c,Op.Mana) || Can(c,Op.Petal)?1:0;
        x[4]=Creature(c)?Math.Min(2,Power(c)/4d):0;
        x[5]=Has(c,"Flying") || Has(c,"Trample")?1:0;
        x[6]=produces(EffectKind.Draw) || produces(EffectKind.Search)?1:0;
        x[7]=play.Target is Guid target && enemy.Find(target)?.Zone==Field?1:0;
        x[8]=c.Commander?1:0;
        x[9]=produces(EffectKind.Create)?1:0;
        int ordinal=(side==You?humanSpells:botSpells)+1;
        x[10]=Math.Min(3,board.Sum(b=>Abilities(b).Count(a=>a.Plan is {} p && p.Whose!=Relation.Opponent &&
            evokes(p.Event) && (p.Event!=Signal.Cast || (p.Filter.EventIndex==0 || p.Filter.EventIndex==ordinal) &&
                Matches(p.Filter,c,b)))));
        var hand=side.In(Hand).Where(h=>h.Id!=c.Id).ToArray();
        x[11]=Math.Min(3,plans.Where(p=>p.Whose!=Relation.Opponent && p.Filter.Subject!=Subject.Source).Sum(p=>p.Event switch {
            Signal.Cast=>hand.Count(h=>!IsLand(h) && Matches(p.Filter,h,c)),
            Signal.Enter=>hand.Count(h=>Rules(h)?.Spell==false && Matches(p.Filter,h,c)),
            Signal.Gain=>hand.Count(h=>HasEffect(h,EffectKind.Gain)),
            Signal.Draw=>hand.Count(h=>HasEffect(h,EffectKind.Draw)),
            Signal.Die or Signal.Sacrifice=>board.Count(Creature),_=>0}));
        x[12]=x[4]*(Has(c,"Haste") || enemy.Life<=12?1:0);
        int burn=steps.Where(e=>e.Kind==EffectKind.Lose && e.Opposing ||
            e.Kind==EffectKind.Damage && play.Target==(side==You?Rival:Self)).Sum(e=>e.Amount);
        x[13]=Math.Min(2,burn/3d);
        x[14]=side.Life<=12 && (Creature(c) || produces(EffectKind.Gain) || x[7]>0)?1:0;
        x[15]=r.Spell && burn>=enemy.Life?1:0;
        return x;
    }

    TrainingAgent.Line? PickFor(PracticeTable side,DuelPolicy policy,TrainingAgent.Line[] lines)
    {
        if(lines.Length<2) return lines.FirstOrDefault();
        var choices=lines.DistinctBy(l=>(PlayableBy(side,l.Card)!.Copy.Name,l.Target,l.Variable,l.Mode,l.Sacrifice)).Take(16).ToArray();
        // Preserve the mana development prior while learning which source to use.
        if(IsLand(PlayableBy(side,choices[0].Card)!)) choices=choices.Where(l=>IsLand(PlayableBy(side,l.Card)!)).ToArray();
        if(choices.Length==1) return choices[0];
        var features=choices.Select(l=>FeaturesFor(side,l)).ToArray();
        var prior=choices.Select((l,i)=>l.Score/8+features[i][15]*6+features[i][21]*4+features[i][24]*4).ToArray();
        if(Simulation || LearnedOpponent && side==Bot)
        {
            // Strategic guidance is separate from the trained move score. Keep
            // immediate wins ahead of setup. Reward actual combinations on board.
            double share=side==Bot?CommanderShare:firstShare??=Life==40?VictoryModel.CommanderShare(player,index):0;
            for(int i=0;i<prior.Length;i++)
            {
                var f=features[i];
                prior[i]+=1.5*f[27]+2*f[29]+share*f[8]*Math.Min(1.5,f[4]) + .25*f[10] + .12*f[11];
            }
        }
        return choices[policy.Choose(features,prior)];
    }

    void RankAttack(PlayCard[] army,PlayCard[] defense,DuelPolicy policy)
    {
        var enemy=Side(!HumanTurn);
        var options=new List<PlayCard[]> {army.Where(c=>attack.Contains(c.Id)).ToArray()};
        void Add(PlayCard[] units)
        {
            if(!options.Any(group=>group.Length==units.Length && group.All(units.Contains))) options.Add(units);
        }
        Add(army);
        Add(army.Where(c=>!defense.Any(d=>CanBlock(d,c))).ToArray());
        Add([]);
        double[] Describe(PlayCard[] units)
        {
            double[] x=new double[DuelPolicy.Features.Length];
            bool free(PlayCard a)=>!defense.Any(d=>CanBlock(d,a));
            x[16]=Math.Min(2,units.Sum(Power)/5d);
            x[17]=Math.Min(3,units.Count(c=>defense.Any(d=>CanBlock(d,c) && Lethal(d,c) && !Lethal(c,d))));
            x[18]=units.Where(free).Sum(Power)>=enemy.Life || units.Any(c=>c.Commander && free(c) &&
                CommanderDamage(c)+Power(c)>=21)?1:0;
            return x;
        }
        var features=options.Select(Describe).ToArray();
        var prior=features.Select((x,i)=>(i==0?1.6:0)+6*x[18]-x[17]).ToArray();
        int pick=policy.Choose(features,prior);
        attack.Clear();
        foreach(var c in options[pick]) attack.Add(c.Id);
    }

    // Both seats go through real payment, targeting, priority and state checks.
    // Private choices that interrupt resolution are handled by the replay driver.
    public bool SimulateSeat()
    {
        if(!Simulation || Choice!=Decision.None || Step==DuelStep.Result) return false;
        if(declaring)
        {
            if(Step==DuelStep.Attack)
            {
                AutoAttack();
                while(!CanAffordAttack && attack.Count>0) attack.Remove(attack.First());
            }
            else AutoBlock();
        }
        else if(Priority && !SplitLocked && (stack.LastOrDefault() is not {Human:true} || PendingGoal(You)))
        {
            if(TryComplete(You)) return true;
            var lines=LinesFor(You).Take(256).OrderByDescending(l=>l.Score).ToArray();
            if(PickFor(You,firstPolicy!,lines) is {} move)
            {
                if(!PlayLine(You,move)) throw new InvalidOperationException($"Rejected simulated play · {PlayableBy(You,move.Card)?.Copy.Name} · {move.Reason} · {Status} · {LastReason} · {log.LastOrDefault()?.Rule}");
                return true;
            }
        }
        string issue=Advance();
        if(issue!="") throw new InvalidOperationException(issue);
        return true;
    }
}
