using static DeckLab.Domain.PlayZone;
namespace DeckLab.Domain;

// Windows sandbox only. Drive the same commands as the desk, without peeking at either
// library or the opponent's hand. Unexpected decisions stop the replay for diagnosis.
internal sealed class DuelPilot(TrainingMatch m)
{
    int landTurn=-1,heldTurn=-1,castTurn=-1;
    public PlayCard? Searched {get;private set;}
    public bool DrawConfirmed {get;private set;}
    public int Actions {get;private set;}
    public void Step()
    {
        if(++Actions>(m.Simulation?1800:800)) throw new InvalidOperationException("Limite de décisions · "+m.Status);
        if(m.SimulateSeat()) return;
        var you=m.You;
        var field=you.In(Field);
        static void Check(string error)
        {
            if(error!="") throw new InvalidOperationException(error);
        }
        switch(m.Choice)
        {
            case Decision.None: break;
            case Decision.Thinking:throw new InvalidOperationException("Wait for the opponent.");
            case Decision.CopyGrave: m.ChooseGraveCopy(m.GraveModels.Where(m.CanCopyModel).MaxBy(m.Power)?.Id);return;
            case Decision.CopyTarget: Check(m.RetargetCopy());return;
            case Decision.Commander: m.ReturnCommander(true);return;
            case Decision.Artist: m.ArtistTarget(false);return;
            case Decision.Library: m.LibraryDraw(false);return;
            case Decision.GraveTarget: m.ChooseGraveyard(false);return;
            case Decision.MayReturn: m.MayReturn(true);return;
            case Decision.OptionalSacrifice: m.OfferPermanent(null);return;
            case Decision.SearchOffer: m.AcceptSearch(true);return;
            case Decision.Search:
                Searched=m.SimulatedSearch()??m.SearchOptions.FirstOrDefault(c=>m.Program(c.Copy.Name)?.Has(Op.Artist)==true)??m.SearchOptions.FirstOrDefault();
                Check(m.ChooseSearch(Searched?.Id));return;
            case Decision.CounterPayment: m.CounterPay(m.CounterProposal()!=null);return;
            case Decision.Inspect: m.Arrange(m.Inspected.Select(c=>c.Id).ToArray(),[]);return;
            case Decision.ProgramMode: m.SelectProgramMode(m.TriggerModes.First());return;
            case Decision.ProgramTarget:
                var trigger=m.AwaitingTarget!;
                var plan=trigger.Effect.Plan!;
                var choices=m.ProgramTargets(true,plan,trigger.Source);
                var pick=plan.Steps.Any(e=>e.Kind==EffectKind.MinusCounter)
                    ? choices.MaxBy(o=>m.Bot.Find(o.Id)!=null?100:you.Find(o.Id) is {} ally && !ally.Commander?m.Health(ally):0)
                    :choices.First();
                Check(m.SelectProgramTarget(pick!.Id));return;
            case Decision.ProgramOption: m.AcceptProgram(true);return;
            case Decision.Proliferate: m.Proliferate();return;
            case Decision.Order: m.OrderTriggers(Enumerable.Range(0,m.OrderOptions.Length).ToArray());return;
            case Decision.RecoverTarget: m.ChooseRecovery(you.In(Graveyard).First(m.Creature).Id);return;
            case Decision.RecoverPay: m.Recover(false);return;
            case Decision.Discard:
                var discard=m.SimulatedDiscard()??you.In(Hand).Where(m.Creature).MinBy(c=>m.Rules(c)?.Value)??you.In(Hand).First();
                Check(m.Discard(discard.Id));return;
            case Decision.AuraColor: m.ChooseAuraColor('B');return;
            case Decision.LoyaltySacrifice: m.OfferLoyalty(null);return;
            case Decision.PrepareTarget: m.SelectPrepareTarget(m.PrepareOptions.First().Id);return;
            default: throw new InvalidOperationException($"{m.Status} · {m.Choice} · {m.Problem}");
        }
        if(m.Declaring && m.Step==DuelStep.Attack)
        {
            foreach(var unit in field.Where(m.Ready))
                if(!m.Bot.In(Field).Any(b=>m.Creature(b) && !b.Tapped && m.Power(b)>=m.Health(unit)
                   && m.Health(b)>m.Power(unit) && (!m.Has(unit,"Flying") || m.Has(b,"Flying") || m.Has(b,"Reach"))))
                    Check(m.ToggleAttack(unit));
            while(!m.CanAffordAttack)
                Check(m.ToggleAttack(field.Where(c=>m.Attackers.Contains(c.Id)).MinBy(m.Power)!));
        }
        if(m.Priority && m.HumanTurn && m.Step is DuelStep.Main or DuelStep.Second && m.StackItems.Count==0)
        {
            var hand=you.In(Hand);
            var spot=m.SuggestedSpot();
            var colors=string.Concat(field.Select(c=>m.Rules(c)?.Produces));
            bool Supported(PlayCard c)=>m.Program(c.Copy.Name)?.Has(Op.Unknown)==false;
            if(landTurn!=m.Turn && hand.Where(c=>m.IsLand(c) && Supported(c)).MaxBy(c=>m.Rules(c)!.Produces.Count(k=>!colors.Contains(k))) is {} land)
            {
                Check(m.Cast(land,spot.X,spot.Y,shock:m.Program(land.Copy.Name)!.Has(Op.Shock) && you.Life>8));
                landTurn=m.Turn;return;
            }
            var army=field.Where(m.Creature).ToArray();
            if(Searched!=null && m.KnownLibraryTop?.Id==Searched.Id &&
               army.FirstOrDefault(c=>m.Ready(c) && m.Program(c.Copy.Name)?.Has(Op.BlackDraw)==true) is {} draw &&
               army.FirstOrDefault(c=>c.Token && m.Black(c)) is {} token)
            {
                Check(m.Sacrifice(you,token.Id,ability:draw.Id));return;
            }
            if(Searched!=null && hand.Any(c=>c.Id==Searched.Id)) DrawConfirmed=true;
            if(army.FirstOrDefault(c=>c.Commander && m.Ready(c) && m.Program(c.Copy.Name)!.Has(Op.Grow)) is {} leader && m.Resources(true)>=2 &&
               army.Where(c=>!c.Commander && c.Token).MaxBy(m.Power) is {} food)
            {
                var target=army.Where(c=>c!=food && !c.Commander).MaxBy(m.Power)??leader;
                Check(m.Sacrifice(you,food.Id,target.Id,leader.Id));return;
            }
            var spells=you.In(PlayZone.Command).Concat(hand.Where(c=>!m.IsLand(c)).OrderByDescending(c=>m.Rules(c)?.Value)).ToArray();
            // With a second-spell payoff, save a lone cheap card for at most one turn.
            if(castTurn!=m.Turn && army.Any(c=>m.Program(c.Copy.Name)?.Instructions.Any(i=>i.Plan is {Event:Signal.Cast,Filter.EventIndex:2})==true) &&
               spells.Count(c=>Supported(c) && m.Rules(c)?.Value<=2 && !m.NeedsTarget(c))==1 &&
               !spells.Any(c=>Supported(c) && m.Rules(c)?.Value>2 && m.Proposal(c)!=null) &&
               (heldTurn==m.Turn || heldTurn<m.Turn-2))
            {
                heldTurn=m.Turn;Check(m.Advance());return;
            }
            foreach(var c in spells)
            {
                var script=m.Program(c.Copy.Name)!;
                if(!Supported(c) || m.Variable(c) || m.DiscardOrLife(c)>0 || script.Has(Op.Tribute) || m.SpellModes(c).Length>0 || m.Proposal(c)==null) continue;
                Guid? target=null;
                if(m.NeedsTarget(c))
                {
                    target=m.Targets(c).FirstOrDefault(o=>m.Bot.Find(o.Id)?.Zone==Field)?.Id;
                    if(target==null) continue;
                }
                Check(m.Cast(c,spot.X,spot.Y,target:target));castTurn=m.Turn;return;
            }
        }
        Check(m.Advance());
    }
}
