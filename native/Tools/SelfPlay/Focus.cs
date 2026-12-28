using DeckLab.Domain;

// A separate curriculum: generate legal engine inputs by crossing events,
// outcomes and costs. There is no labelled "correct choice" or scripted win.
static class Focus
{
    public static (TrainingDeck[] Decks, Dictionary<string,OracleCard> Cards) Create(int seed,bool diverse=false)
    {
        var rng=new Random(seed);
        var cards=new Dictionary<string,OracleCard>();
        var decks=new List<TrainingDeck>();
        var land=new OracleCard("Forest","Basic Land — Forest","",0,"","G","G",false,[]);
        cards.Add(land.Name,land);
        string[] events=["Whenever you gain life","Whenever an opponent loses life",
            "Whenever you draw a card","Whenever another creature you control enters"];
        string[] outputs=["you gain 1 life","each opponent loses 1 life","you draw a card"];
        for(int i=0;i<16;i++)
        {
            var rows=new List<DeckLine>{new(land.Name,24,"","","nonfoil",DeckZone.Main)};
            void Add(string type,string text,int cost,int power)
            {
                var card=OracleTrial.Card(type,text) with {Name=$"Sample {i}-{rows.Count}",Power=power,Toughness=power,
                    Cost="{"+cost+"}",Value=cost};
                var script=TrainingOracle.Compile(card);
                if(script.Has(Op.Unknown)) throw new InvalidDataException(script.Missing);
                cards.Add(DeckStudy.Canonical(card.Name),card);
                rows.Add(new(card.Name,4,"","","nonfoil",DeckZone.Main));
            }
            if(diverse && i%4!=3)
            {
                // Randomize a resource threshold independently of the enablers.
                string goal=(i%4) switch {
                    0=>$"you have {rng.Next(23,29)} or more life",
                    1=>$"you control {rng.Next(3,6)} or more creatures",
                    _=>$"an opponent has {rng.Next(5,12)} or fewer life"};
                Add("Enchantment",$"At the beginning of your upkeep, if {goal}, you win the game.",rng.Next(1,4),0);
                Add("Creature","Whenever another creature you control enters, you gain 1 life.",2,1);
                Add("Creature","Whenever you gain life, each opponent loses 1 life.",2,1);
                Add("Creature","Whenever you draw a card, you gain 1 life.",2,1);
                Add("Creature",$"When this creature enters, you gain {rng.Next(2,5)} life.",rng.Next(1,4),1);
            }
            else
            {
                // Only life drain cycles in this group. Neither repeated draws
                // nor token creation can recurse without a stopping condition.
                foreach(int e in new[]{0,1,2,3})
                {
                    int effect=e switch {0=>1,1=>0,2=>rng.Next(2),_=>rng.Next(3)};
                    Add("Creature",events[e]+", "+outputs[effect]+".",rng.Next(1,4),rng.Next(1,3));
                }
            }
            foreach(var effect in outputs)
                Add("Creature","When this creature enters, "+effect+".",rng.Next(1,4),rng.Next(1,3));
            Add("Creature","Flying",2,2);
            Add("Creature","",3,4);
            decks.Add(new TrainingDeck("Scenario "+i,"Synthetic",rows.ToArray()){PublicId="scenario-"+i});
        }
        return (decks.ToArray(),cards);
    }
}
