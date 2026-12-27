using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;
namespace DeckLab.Tests;

public partial class AbilityLanguageTests
{
    const string Flurry="Flurry — Whenever you cast your second spell each turn, copy that spell if it targets a permanent or player, and you may choose new targets for the copy. If you don't copy a spell this way, draw a card.";
    const string Mage="Magecraft — Whenever you cast or copy an instant or sorcery spell, draw a card.";
    const string Swords="Exile target creature. Its controller gains life equal to its power.";

    [Fact]
    public void SecondSpellCopiesBeforeOriginalAndMagecraftSeesBoth()
    {
        var m=Duel(("Leader",Flurry,"Creature"),("Mage",Mage,"Creature"),("First","","Artifact"),
            ("Removal",Swords,"Instant"),("Victim","","Creature"),("Other","","Creature"));
        Place(m.You,"Leader",Field);Place(m.You,"Mage",Field);
        var a=Place(m.Bot,"Victim",Field);
        var b=Place(m.You,"Other",Field);
        Assert.Empty(m.Cast(Place(m.You,"First",Hand),0,0));m.Advance();
        var removal=Place(m.You,"Removal",Hand);
        Assert.Empty(m.Cast(removal,0,0,target:a.Id));
        Assert.Equal(Decision.Order,m.Choice);
        var order=m.OrderOptions;
        int trigger=Array.FindIndex(order,t=>t.Effect.Code==Op.Flurry);
        Assert.Empty(m.OrderTriggers(trigger,1-trigger));
        m.Advance();
        Assert.Equal(Decision.CopyTarget,m.Choice);
        Assert.NotEmpty(m.RetargetCopy(removal.Id));
        Assert.Empty(m.RetargetCopy(b.Id));
        Assert.Single(m.StackItems,i=>i.IsCopy);
        m.Advance();m.Advance();
        Assert.Equal(Exile,m.You.Find(b.Id)!.Zone);
        Assert.Equal(Field,m.Bot.Find(a.Id)!.Zone);
        Assert.Equal(PlayZone.Stack,m.You.Find(removal.Id)!.Zone);
        m.Advance();m.Advance();
        Assert.Equal((22,22),(m.You.Life,m.Bot.Life));
        Assert.Equal(Exile,m.Bot.Find(a.Id)!.Zone);
        Assert.Equal(2,m.DrawsThisTurn(true));
        Assert.Single(m.You.In(Graveyard));Assert.Empty(m.StackItems);
    }
    [Fact]
    public void UntargetedSecondSpellDrawsOnceAndThirdDoesNot()
    {
        var m=Duel(("Leader",Flurry,"Creature"),("One","","Artifact"),("Two","","Artifact"),("Three","","Artifact"));
        Place(m.You,"Leader",Field);
        foreach(var name in new[]{"One","Two","Three"})
        {
            Assert.Empty(m.Cast(Place(m.You,name,Hand),0,0));
            if(name=="Two")
            {
                Assert.Equal(Op.Flurry,m.StackItems.Last().Effect.Code);
                m.Advance();
            }
            Assert.Single(m.StackItems);
            m.Advance();
        }
        Assert.Single(m.You.Hand);
    }
    [Fact]
    public void CostReductionOnlyConcernsInstantOrSorceryGenericMana()
    {
        var m=TableWithCosts(new(){{"Spell","{1}{G}"},{"Unit","{1}{G}"}},
            ("Reducer","Instant and sorcery spells you cast cost {1} less to cast.","Creature"),
            ("Spell","Draw a card.","Instant"),("Unit","","Creature"));
        Place(m.You,"Reducer",Field);
        Assert.NotEmpty(m.Cast(Place(m.You,"Unit",Hand),0,0));
        Assert.Empty(m.Cast(Place(m.You,"Spell",Hand),0,0));
        m.Advance();Assert.Single(m.You.In(Graveyard));
    }
    [Fact]
    public void AttackPaymentPrecedesDeclarationWithoutTappingAttackersForMana()
    {
        var m=Duel(("Tax","Creatures can't attack you unless their controller pays {2} for each creature they control that's attacking you.","Enchantment"),("Attacker","","Creature"));
        Place(m.Bot,"Tax",Field);
        var unit=Place(m.You,"Attacker",Field);
        Until(m,DuelStep.Attack);
        Assert.Empty(m.ToggleAttack(unit));
        Assert.NotEmpty(m.Advance());Assert.True(m.Declaring);Assert.Equal(1,m.Resources(true));
        Place(m.You,"Forest",Field);
        Assert.Empty(m.Advance());
        Assert.True(m.You.Find(unit.Id)!.Tapped);Assert.Equal(0,m.Resources(true));
    }
    [Fact]
    public void OpposingLandColorsIgnoreTappedStateAndCannotBootstrapEachOther()
    {
        var m=Duel(("Orchard","{T}: Add one mana of any color that a land an opponent controls could produce.","Land"));
        Place(m.You,"Orchard",Field);Place(m.Bot,"Orchard",Field);
        var forest=m.Bot.In(Field).First(c=>c.Copy.Name=="Forest");
        m.Bot.Change(forest.Id,tap:true);Assert.Equal(2,m.Resources(true));
        m.Bot.Move(forest.Id,Graveyard);Assert.Equal(2,m.Resources(true));
        m.You.Move(m.You.In(Field).First(c=>c.Copy.Name=="Forest").Id,Graveyard);
        Assert.Equal(0,m.Resources(true));Assert.Equal(0,m.Resources(false));
    }
    [Fact]
    public void UnmarkedDeckOffersCompatibleCommandersWithoutModifyingPrintOrder()
    {
        var cards=new[]{
            OracleTrial.Card("Legendary Creature","") with {Name="Leader",Identity="RU"},
            OracleTrial.Card("Legendary Creature","") with {Name="Other",Identity="U"},
            OracleTrial.Card("Basic Land — Mountain","") with {Name="Mountain",Identity="R"}};
        var lines=cards.Select(c=>new DeckLine(c.Name,c.Land?98:1,"","","nonfoil",DeckZone.Main)).ToArray();
        var raw=new TrainingDeck("Export","",lines);
        var index=cards.ToDictionary(c=>c.Name);
        var option=Assert.Single(raw.CommanderOptions(index));
        Assert.Equal("Leader",option.Commanders);
        Assert.Equal((100,0),(raw.Main,raw.Leaders));Assert.True(option.Fits(true));
        var small=raw with {Lines=[lines[2] with {Quantity=40}]};
        Assert.False(small.Fits(false));
        Assert.Throws<ArgumentException>(()=>new TrainingMatch(small,small,index,20,false,true,strict:true,practice:true));
        var m=new TrainingMatch(small,small,index,20,false,true,practice:true);
        Assert.Equal(33,m.You.Remaining);
    }
}
