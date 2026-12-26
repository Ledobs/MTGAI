using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

// Disposable duel. No reference to the active decks, user database, or network.
public static class OracleTrial
{
    const string Probe="Prototype";
    public static OracleCard Card(string type,string text)=>new(Probe,type,text.Trim(),0,"{0}","","",false,[],Power:2,Toughness:2);
    public static TrainingMatch Prepare(OracleCard probe)
    {
        var forest=new OracleCard("Forest","Basic Land — Forest","",0,"","","G",false,[]);
        DeckLine Row(string name,int n)=>new(name,n,"","","nonfoil",DeckZone.Main);
        var deck=new TrainingDeck("Essai","",[Row(forest.Name,59),Row(probe.Name,1)]);
        var other=new TrainingDeck("Témoin","",[Row(forest.Name,60)]);
        var duel=new TrainingMatch(deck,other,new Dictionary<string,OracleCard>{{probe.Name,probe},{forest.Name,forest}},20,false,true,42){StopAll=true};
        duel.Advance();
        duel.Advance();
        var t=duel.You;
        foreach(var card in t.In(Hand)) t.Move(card.Id,Library,bottom:true);
        var c=t.In(Library).First(c=>c.Copy.Name==probe.Name);
        t.Move(c.Id,Hand);
        foreach(var side in new[]{duel.You,duel.Bot})
        {
            side.CreateToken("Bear 2/2",.1,.4,definition:new("Bear","green",2,2,[],[]));
            foreach(var land in side.In(Library).Where(p=>p.Copy.Name==forest.Name).Take(3))
                side.Move(land.Id,Field);
        }
        return duel;
    }
}
