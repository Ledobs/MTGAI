using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Domain.PlayZone;

namespace DeckLab.Client;

public partial class PlayDesk
{
    void OracleDesk(Action back,string? example=null)
    {
        var body=new VerticalStackLayout{Spacing=10};
        var type=PickOne(["Creature","Artifact","Enchantment","Instant","Sorcery"]);
        var editor=new Editor{
            Text=example??"When this creature enters, create two 2/2 green Wolf creature tokens with vigilance.\nWhenever another creature you control enters, you gain 2 life.",
            HeightRequest=example==null?112:154,MaxLength=4096,FontSize=16,TextColor=Colors.White,BackgroundColor=Color.FromArgb("#252438")};
        var result=new VerticalStackLayout{Spacing=7};
        body.Add(DuelButton("Retour",back));
        body.Add(Line("Interpréter une carte","#FFCB91",24));
        body.Add(Line("Colle le texte Oracle anglais, une capacité par ligne. Utilise « this creature » ou « Prototype » pour le nom de la carte."));
        body.Add(type);body.Add(editor);
        void Read()
        {
            result.Clear();
            if(string.IsNullOrWhiteSpace(editor.Text) || type.SelectedIndex<0) return;
            var probe=OracleTrial.Card(type.SelectedItem.ToString()!,editor.Text);
            var script=TrainingOracle.Compile(probe);
            result.Add(Line(script.Status,script.Has(Op.Unknown)?"#FFCB91":"#9AEDD5",18));
            foreach(var a in script.Instructions)
            {
                result.Add(Line(a.Clause,"#D0CBDD",14));
                result.Add(Line(a.Interpretation is {} ai?$"IA locale · {ai.Model} · score minimal {ai.MinScore:P0} · {ai.Roles}":
                    a.Code==Op.Unknown?"Interprétation non validée":"Interpréteur historique","#AEBDD3",13));
                result.Add(Line(a.Plan?.Description??(a.Code==Op.Unknown?"À vérifier manuellement":a.Code.ToString()),
                    a.Code==Op.Unknown?"#FFCB91":"#9AEDD5"));
            }
            if(LocalOpponent.Available)
            {
                var note=Line("Lecture indicative · sans effet sur la partie.","#AEBDD3",14);
                var explain=DuelButton("Demander une explication à Qwen",()=>{});
                explain.Clicked+=async (_,_)=>{
                    explain.IsEnabled=false;note.Text="Analyse locale…";
                    try
                    {
                        var plan=string.Join("\n",script.Instructions.Select(a=>a.Plan?.Description??a.Code.ToString()));
                        note.Text="Hypothèse de Qwen · à vérifier\n"+await LocalOpponent.Shared.Explain(probe.Text,plan,default);
                    }
                    catch(Exception){note.Text="Explication indisponible. Le plan affiché reste inchangé.";}
                    finally {explain.IsEnabled=true;}
                };
                result.Add(explain);result.Add(note);
            }
            if(script.Has(Op.Unknown)) return;
            result.Add(Line("Essai isolé à 20 PV · coût {0} · créature 2/2 · un Bear 2/2 et trois Forest de chaque côté.","#AEBDD3",14));
            result.Add(DuelButton("Essayer sur la Stack",()=>Trial(OracleTrial.Prepare(probe),()=>Overlay(body)),true));
        }
        type.SelectedIndexChanged+=(_,_)=>result.Clear();
        editor.TextChanged+=(_,_)=>result.Clear();
        body.Add(DuelButton("Interpréter",Read,true));
        body.Add(result);Read();Overlay(body);
    }

    void Trial(TrainingMatch m,Action back)
    {
        var body=new VerticalStackLayout{Spacing=9};
        var targets=new VerticalStackLayout{Spacing=5};
        var card=m.You.In(Hand).Single();
        int start=m.Log.Count;
        void Buttons(TrainingMatch.TargetOption[] options,Func<Guid?,string> play)
        {
            targets.Clear();
            if(options.Length==0) {Refresh(play(null));return;}
            targets.Add(Line("Target","#FFCB91"));
            foreach(var o in options)
                targets.Add(DuelButton(o.Name,()=>Refresh(play(o.Id))));
        }
        void Refresh(string error)
        {
            body.Clear();targets.Clear();
            body.Add(DuelButton("Retour au texte Oracle",back));
            body.Add(Line("Duel d’essai · "+m.Phase,"#FFCB91",22));
            body.Add(Line($"Toi · {m.You.Life} PV · Hand {m.You.Hand.Count}     /     IA · {m.Bot.Life} PV"));
            body.Add(Line("Battlefield · "+string.Join(" · ",m.You.In(Field).Where(c=>c.Copy.Name!="Forest")
                .Select(c=>c.Copy.Name+(m.Creature(c)?$" ({m.Power(c)}/{m.Health(c)})":""))),"#AEBDD3"));
            body.Add(Line($"Stack · {m.StackItems.Count}","#9AEDD5",18));
            foreach(var i in m.StackItems.Reverse())
                body.Add(Line(i.Source.Copy.Name+"  →  "+TrainingMatch.EffectLabel(i)));
            if(error!="") body.Add(Line(Issue(error)+" "+m.LastReason,"#FFCB91"));
            if(error!="" && m.You.Find(card.Id)?.Zone==Hand) return;
            if(m.Choice is Decision.NameCard or Decision.SelectTop) ResourcePanel(body,m,()=>Refresh(""));
            else if(m.Choice==Decision.Inspect) InspectionPanel(body,m,()=>Refresh(""));
            else if(m.Choice==Decision.OptionalSacrifice)
            {
                foreach(var unit in m.OptionalVictims()) body.Add(DuelButton("Sacrifice · "+unit.Copy.Name,()=>Refresh(m.OfferPermanent(unit.Id))));
                body.Add(DuelButton("Décliner",()=>Refresh(m.OfferPermanent(null))));
            }
            else if(m.Choice==Decision.SearchOffer)
            {
                body.Add(DuelButton("Search",()=>Refresh(m.AcceptSearch(true))));
                body.Add(DuelButton("Décliner",()=>Refresh(m.AcceptSearch(false))));
            }
            else if(m.Choice==Decision.Search) SearchPanel(body,m,(id,grave)=>Refresh(m.ChooseSearch(id,grave)));
            else if(m.Choice==Decision.Library)
            {
                body.Add(DuelButton("Draw "+m.ExtraDraws,()=>Refresh(m.LibraryDraw(true)),true));
                body.Add(DuelButton("Passer",()=>Refresh(m.LibraryDraw(false))));
            }
            else if(m.Choice==Decision.SelectCards) LibrarySelect(body,m,()=>Refresh(""));
            else if(m.Choice==Decision.PlayerSacrifice)
                foreach(var candidate in m.You.In(Field).Where(m.Creature))
                    body.Add(DuelButton("Sacrifice · "+candidate.Copy.Name,()=>Refresh(m.ChooseSacrifice(candidate.Id))));
            else if(m.Choice==Decision.Discard)
            {
                body.Add(Line(m.DiscardPrompt));
                foreach(var c in m.You.In(Hand)) body.Add(DuelButton(c.Copy.Name,()=>Refresh(m.Discard(c.Id))));
            }
            else if(m.Choice==Decision.ProgramMode)
                foreach(var mode in m.TriggerModes)
                    body.Add(DuelButton("Mode · "+mode.Plan!.Summary(),()=>Refresh(m.SelectProgramMode(mode))));
            else if(m.Choice==Decision.Proliferate)
            {
                HashSet<Guid> selected=[];
                foreach(var option in m.ProliferateOptions())
                {
                    var check=new CheckBox();
                    check.CheckedChanged+=(_,e)=>{if(e.Value) selected.Add(option.Id);else selected.Remove(option.Id);};
                    body.Add(new HorizontalStackLayout{Children={check,Line(option.Name)}});
                }
                body.Add(DuelButton("Proliferate",()=>Refresh(m.Proliferate([..selected]))));
            }
            else if(m.Choice==Decision.ProgramTarget)
                foreach(var o in m.ProgramTargets(true,m.AwaitingTarget!.Effect.Plan!,m.AwaitingTarget.Source))
                    body.Add(DuelButton("Target · "+o.Name,()=>Refresh(m.SelectProgramTarget(o.Id))));
            else if(m.Choice==Decision.ProgramOption)
            {
                body.Add(DuelButton("Accepter",()=>Refresh(m.AcceptProgram(true))));
                body.Add(DuelButton("Décliner",()=>Refresh(m.AcceptProgram(false))));
            }
            else if(m.Choice==Decision.Order)
                body.Add(DuelButton("Valider l’ordre affiché (haut en premier)",()=>Refresh(m.OrderTriggers(Enumerable.Range(0,m.OrderOptions.Length).Reverse().ToArray()))));
            else if(m.Choice!=Decision.None) body.Add(Line("Essai suspendu · choix à faire en duel complet · "+m.Choice,"#FFCB91"));
            else if(m.Step!=DuelStep.Result)
            {
                body.Add(DuelButton(m.StackItems.Count>0?"Pass Priority":"Continuer",()=>Refresh(m.Advance()),true));
                foreach(var (source,a) in m.Activations(m.You))
                {
                    if(a.Plan!.Cost is {Quantity:>1} or {DiscardCard:true} || a.Plan.Players!=null)
                        body.Add(Line(a.Clause+" · Coût et choix à essayer dans le duel complet."));
                    else if(a.Plan.Cost?.Offering==null)
                        body.Add(DuelButton(a.Plan.Description,()=>Buttons(m.ProgramTargets(true,a.Plan,source),id=>m.ActivatePlan(source.Id,a,id))));
                    else foreach(var food in m.Offerings(m.You,source,a))
                    {
                        body.Add(DuelButton(a.Plan.Description+" · "+food.Copy.Name,()=>Buttons(m.ProgramTargets(true,a.Plan,source),id=>m.ActivatePlan(source.Id,a,id,food.Id))));
                        if(a.Plan.OptionalTarget) body.Add(DuelButton("Sans cible · Sacrifice "+food.Copy.Name,()=>Refresh(m.ActivatePlan(source.Id,a,null,food.Id))));
                    }
                }
            }
            body.Add(targets);
            body.Add(Line("Journal · du plus récent au plus ancien","#AEBDD3",14));
            foreach(var e in m.Log.Skip(start).Reverse().Take(10)) body.Add(Line(EventText(e),"#D0CBDD",14));
        }
        body.Add(DuelButton("Retour au texte Oracle",back));
        var handActions=m.Activations(m.You).Where(a=>a.Source.Id==card.Id).ToArray();
        foreach(var (source,ability) in handActions)
            body.Add(DuelButton(ability.Plan!.Description,()=>Refresh(m.ActivatePlan(source.Id,ability))));
        if(m.SpellModes(card) is {Length:>0} modes)
        {
            body.Add(Line("Choisir le mode du spell","#FFCB91",22));
            foreach(var mode in modes.Where(a=>!m.NeedsTarget(card,a) || m.Targets(card,a).Length>0))
                body.Add(DuelButton(mode.Plan!.Summary(),()=>Buttons(m.Targets(card,mode),id=>m.Cast(card,.5,.5,target:id,mode:mode))));
            body.Add(targets);
        }
        else
        {
            void CastTrial()=>Buttons(m.Targets(card),id=>m.Cast(card,.5,.5,target:id));
            if(handActions.Length>0) body.Add(DuelButton("Cast · "+card.Copy.Name,CastTrial));
            else body.Add(Line("Choisir la cible du spell","#FFCB91",22));
            body.Add(targets);
            if(handActions.Length==0) CastTrial();
        }
        Overlay(body);
    }
}
