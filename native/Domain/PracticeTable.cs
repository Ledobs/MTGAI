namespace DeckLab.Domain;

public enum PlayZone { Hand, Field, Library, Graveyard, Exile, Command, Reserve, Stack }

public sealed record PlayCard(Copy Copy, PlayZone Zone, bool Commander=false, bool Token=false,
    bool Tapped=false, bool Reverse=false, int Counters=0, double X=0, double Y=0, bool Frozen=false,TokenKind Kind=TokenKind.None,bool EnchantmentOnly=false,int Instance=0,int BonusPower=0,TokenSpec? Definition=null,bool PlayByOpponent=false,bool Foreign=false,string Granted="",int BonusToughness=0,int Regeneration=0,int MinusCounters=0,bool Offspring=false)
{
    public Guid Id=>Copy.Id;
    public string? CopiedFrom {get;init;}
    public OracleCard? SpellFace {get;init;}
    public int Loyalty {get;init;}
    public int LoyaltyTurn {get;init;}=-1;
    public bool Prepared {get;init;}
    public bool Silenced {get;init;}
    public Guid? Attached {get;init;}
    public int AttachedInstance {get;init;}
    public string ExtraMana {get;init;}="";
}

// Standalone manual table. Only the initial snapshot is read, never the inventory journal.
// Ordering within a zone is significant. The first library card is the top, the last permanent is in front.
public sealed class PracticeTable
{
    sealed record State(List<PlayCard> Cards,int Life,int Turn=1,int Mulligans=0,int Poison=0,int Energy=0,Guid? KnownTop=null);
    readonly List<State> history=[];
    int cursor;
    internal bool TrackInstances {get;init;}
    readonly int? seed;
    int shuffles;
    // Saved states are never mutated. Do not retain a second manual undo chain in checkpoints.
    internal PracticeTable Fork()=>new(Now,seed,shuffles){TrackInstances=TrackInstances};
    PracticeTable(State state,int? seed,int shuffles)
    {
        history.Add(state);
        this.seed=seed;
        this.shuffles=shuffles;
    }
    internal void BeginTurn(bool increment)
    {
        UntapAll();
        if(increment) Save(Now with {Turn=Turn+1});
    }
    Random ShuffleSource()=>seed is int value?new Random(unchecked(value+shuffles++)):Random.Shared;
    State Now=>history[cursor];
    public bool CanUndo=>cursor>0;
    public bool CanRedo=>cursor+1<history.Count;
    public int Life=>Now.Life;
    public int Poison=>Now.Poison;
    public int Energy=>Now.Energy;
    public int Turn=>Now.Turn;
    public int Mulligans=>Now.Mulligans;
    public PlayCard[] In(PlayZone zone)=>Now.Cards.Where(c=>c.Zone==zone).ToArray();
    public IReadOnlyList<Copy> Hand=>In(PlayZone.Hand).Select(c=>c.Copy).ToArray();
    public IReadOnlyList<Copy> Battlefield=>In(PlayZone.Field).Select(c=>c.Copy).ToArray();
    public int Remaining=>Now.Cards.Count(c=>c.Zone==PlayZone.Library);
    public PlayCard? Find(Guid id)=>Now.Cards.Find(c=>c.Id==id);

    public PracticeTable(Snapshot view, Guid deck,int? initialLife=null,int? seed=null)
    {
        this.seed=seed;
        var cards=new List<PlayCard>();
        if(view.Lists.TryGetValue(deck,out var lines))
        {
            var plans=view.Plans.GetValueOrDefault(deck);
            for(int i=0;i<lines.Length;i++)
            {
                var row=lines[i];
                if(row.Zone==DeckZone.Maybe) continue;
                var zone=row.Zone switch {
                    DeckZone.Main=>PlayZone.Library, DeckZone.Commander=>PlayZone.Command,
                    _=>PlayZone.Reserve
                };
                var quote=view.Catalog is {} info ? plans?[i].Print?.Quote(info,row.Finish) : null;
                for(int j=0;j<row.Quantity;j++)
                    cards.Add(new(new Copy(Guid.NewGuid(),row.Name,row.Code,row.Number,[],[]){Market=quote},
                        zone,zone==PlayZone.Command));
            }
        }
        else cards.AddRange(view.Copies.Where(c=>c.For(deck)!=Readiness.Unlinked)
            .Select(c=>new PlayCard(c,PlayZone.Library)));
        Deal(cards);
        history.Add(new(cards,initialLife ?? (cards.Any(c=>c.Commander)?40:20)));
    }

    void Deal(List<PlayCard> cards)
    {
        var pool=cards.Where(c=>c.Zone is PlayZone.Library or PlayZone.Hand).ToArray();
        cards.RemoveAll(c=>c.Zone is PlayZone.Library or PlayZone.Hand);
        ShuffleSource().Shuffle(pool);
        cards.AddRange(pool.Select((c,i)=>c with { Zone=i<7 ? PlayZone.Hand : PlayZone.Library }));
    }

    void Save(State next)
    {
        if(CanRedo) history.RemoveRange(cursor+1,history.Count-cursor-1);
        if(next.KnownTop is Guid known && next.Cards.Find(c=>c.Zone==PlayZone.Library)?.Id!=known)
            next=next with {KnownTop=null};
        history.Add(next);
        if(history.Count>101) history.RemoveAt(0);
        cursor=history.Count-1;
    }
    public void Undo() { if(CanUndo) cursor--; }
    public void Redo() { if(CanRedo) cursor++; }
    public void Adjust(int life=0,int poison=0,int energy=0)=>Save(Now with {
        Life=Now.Life+life,Poison=Math.Max(0,Now.Poison+poison),Energy=Math.Max(0,Now.Energy+energy) });

    public bool CanMulligan=>Turn==1 && Now.Cards.All(c=>c.Zone is PlayZone.Hand or PlayZone.Library or PlayZone.Reserve or PlayZone.Command)
        && Hand.Count==Math.Min(7,Remaining+Hand.Count);
    public void Mulligan()
    {
        if(!CanMulligan) return;
        var cards=Now.Cards.ToList();
        Deal(cards);
        Save(Now with { Cards=cards,Mulligans=Mulligans+1 });
    }

    internal void Mark(Guid id,Func<PlayCard,PlayCard> update)=>
        Save(Now with {Cards=Now.Cards.Select(c=>c.Id==id?update(c):c).ToList()});
    internal void TransferTo(Guid id,PracticeTable destination)
    {
        var card=Find(id)!;
        Save(Now with {Cards=Now.Cards.Where(c=>c.Id!=id).ToList()});
        destination.Save(destination.Now with {Cards=[..destination.Now.Cards,card with {Foreign=!card.Foreign,PlayByOpponent=false}]});
    }
    internal void RandomBottom(PlayCard[] cards,PlayCard? keep)
    {
        if(cards.Length>1) ShuffleSource().Shuffle(cards);
        var ordered=Now.Cards.Except(cards).Where(c=>c!=keep).ToList();
        ordered.AddRange(cards);
        if(keep!=null) ordered.Insert(0,keep);
        Save(Now with {Cards=ordered,KnownTop=keep?.Id});
    }
    public void Shuffle()=>ShuffleExcept(null,false);
    internal PlayCard? KnownTop=>Now.KnownTop is Guid id?Find(id):null;
    internal void PutKnownTop(PlayCard card)=>Save(Now with {
        Cards=[card,..Now.Cards.Where(c=>c.Id!=card.Id)],KnownTop=card.Id});
    // CR 701.24b. No zone change and no intermediate top.
    internal void ShuffleExcept(PlayCard? top,bool remember)
    {
        var pool=In(PlayZone.Library).Where(c=>c.Id!=top?.Id).ToArray();
        if(pool.Length>1) ShuffleSource().Shuffle(pool);
        else if(top==null && Now.KnownTop==null) return;
        List<PlayCard> cards=[];
        if(top!=null) cards.Add(top);
        cards.AddRange(pool);
        cards.AddRange(Now.Cards.Where(c=>c.Zone!=PlayZone.Library));
        Save(Now with {Cards=cards,KnownTop=remember?top?.Id:null});
    }

    // Free-play shortcuts must not mutate a live duel outside the rules engine.
    public bool Draw()=>!TrackInstances && DrawFromLibrary();
    internal bool DrawFromLibrary()
    {
        if(Now.Cards.Find(c=>c.Zone==PlayZone.Library) is not {} top) return false;
        Move(top.Id,PlayZone.Hand);
        return true;
    }

    public void NextTurn()
    {
        if(TrackInstances) return;
        var cards=Now.Cards.Select(c=>c.Tapped && !c.Frozen ? c with {Tapped=false} : c).ToList();
        if(cards.Find(c=>c.Zone==PlayZone.Library) is {} top)
        {
            cards.Remove(top);
            cards.Add(top with {Zone=PlayZone.Hand});
        }
        Save(Now with {Cards=cards,Turn=Turn+1});
    }

    public void UntapAll()
    {
        if(Now.Cards.Any(c=>c.Tapped))
            Save(Now with { Cards=Now.Cards.Select(c=>c.Tapped ? c with {Tapped=false}:c).ToList() });
    }

    public void Toggle(Copy card)
    {
        if(Find(card.Id) is { Zone:PlayZone.Hand or PlayZone.Field } c)
            Move(card.Id,c.Zone==PlayZone.Hand ? PlayZone.Field : PlayZone.Hand);
    }

    public void Move(Guid id,PlayZone zone,double x=0,double y=0,bool bottom=false,bool tapped=false,int? handIndex=null,bool enchantmentOnly=false)
    {
        if(Find(id) is not {} card || zone==PlayZone.Command && !card.Commander ||
            !double.IsFinite(x) || !double.IsFinite(y) || !Enum.IsDefined(zone)) return;
        var cards=Now.Cards.ToList();
        cards.Remove(card);
        if(zone==PlayZone.Field)
            cards.Add(card with {Zone=zone,X=Math.Clamp(x,0,1),Y=Math.Clamp(y,0,1),Tapped=card.Tapped || tapped,
                Instance=card.Instance+(TrackInstances && card.Zone!=zone?1:0),EnchantmentOnly=card.Zone==zone?card.EnchantmentOnly:enchantmentOnly});
        else if(!card.Token)
        {
            var fresh=new PlayCard(card.Copy,zone,card.Commander,Foreign:card.Foreign,Instance:card.Instance+(TrackInstances && card.Zone!=zone?1:0));
            if(zone==PlayZone.Library && !bottom) cards.Insert(0,fresh);
            else if(zone==PlayZone.Hand && handIndex is int index &&
                cards.Where(c=>c.Zone==zone).ElementAtOrDefault(index) is {} before)
                cards.Insert(cards.IndexOf(before),fresh);
            else cards.Add(fresh);
        }
        Save(Now with {Cards=cards});
    }

    public void Change(Guid id,bool tap=false,int counters=0,bool flip=false,bool freeze=false)
    {
        if(Find(id) is not {Zone:PlayZone.Field} c) return;
        var cards=Now.Cards.ToList();
        cards[cards.IndexOf(c)]=c with { Tapped=c.Tapped^tap, Frozen=c.Frozen^freeze, Counters=Math.Max(0,c.Counters+counters),
            Reverse=c.Reverse^(flip && c.Copy.Market?.Card.Back!=null) };
        Save(Now with {Cards=cards});
    }

    internal void Boost(Guid id,int power)
    {
        if(Find(id) is not {Zone:PlayZone.Field} c) return;
        var cards=Now.Cards.ToList();
        cards[cards.IndexOf(c)]=c with {BonusPower=c.BonusPower+power};
        Save(Now with {Cards=cards});
    }

    public void CreateToken(string name,double x,double y,Copy? source=null,TokenKind kind=TokenKind.None,TokenSpec? definition=null)
    {
        if(string.IsNullOrWhiteSpace(name) || !double.IsFinite(x) || !double.IsFinite(y)) return;
        var copy=source==null ? new Copy(Guid.NewGuid(),name,"","",[],[]) : source with {Id=Guid.NewGuid()};
        if(source==null && kind==TokenKind.None)
            kind=name switch {"Pest 1/1"=>TokenKind.Pest,"Saproling 1/1"=>TokenKind.Saproling,_=>TokenKind.None};
        var token=new PlayCard(copy,PlayZone.Field,Token:true,Kind:kind,Definition:definition,X:Math.Clamp(x,0,1),Y:Math.Clamp(y,0,1));
        Save(Now with { Cards=[..Now.Cards,token] });
    }
}
