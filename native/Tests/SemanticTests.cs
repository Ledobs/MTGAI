using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public partial class AbilityLanguageTests
{
    [Theory]
    [InlineData("Upon casting your fifth spell this turn, draw three cards, then gain 4 life.",Signal.Cast,Relation.You,5,EffectKind.Draw,3)]
    [InlineData("Every time an opponent draws their second card in a turn, you gain 2 life.",Signal.Draw,Relation.Opponent,2,EffectKind.Gain,2)]
    [InlineData("Each time another creature you control comes into play, each opponent loses 3 life.",Signal.Enter,Relation.You,0,EffectKind.Lose,3)]
    [InlineData("When an opponent loses life, you draw two cards.",Signal.Loss,Relation.Opponent,0,EffectKind.Draw,2)]
    [InlineData("Whenever you gain life, each opponent loses 1 life.",Signal.Gain,Relation.You,0,EffectKind.Lose,1)]
    [InlineData("When a player casts an instant or sorcery spell, surveil 2.",Signal.Cast,Relation.Either,0,EffectKind.Surveil,2)]
    [InlineData("Whenever you cast or copy an instant or sorcery spell, draw a card.",Signal.Cast,Relation.You,0,EffectKind.Draw,1)]
    public void SemanticRoles(string text,Signal signal,Relation who,int index,EffectKind effect,int amount)
    {
        var action=Assert.Single(TrainingOracle.Compile(OracleTrial.Card("Creature",text)).Instructions);
        Assert.NotNull(action.Interpretation);
        var p=action.Plan!;
        Assert.Equal((signal,who,index),(p.Event,p.Whose,p.Filter.EventIndex));
        Assert.Equal((effect,amount),(p.Steps[0].Kind,p.Steps[0].Amount));
        Assert.Equal(text.Contains("each opponent loses"),p.Steps[0].Opposing);
        Assert.Equal(text.Contains("or copy"),p.AlsoOnCopy);
    }

    [Theory]
    [InlineData("Whenever you cast your third creature spell each turn, gain 2 life.")]
    [InlineData("Whenever you cast a spell, draw two cards unless you lose life.")]
    [InlineData("Whenever you cast a spell, you may gain 3 life instead.")]
    [InlineData("Whenever an opponent casts a spell, draw two cards and invent a keyword.")]
    [InlineData("Whenever you cast a spell, copy that spell if it targets a land.")]
    [InlineData("Whenever you don't gain life, draw a card.")]
    public void SemanticAbstention(string text)
    {
        var actions=TrainingOracle.Compile(OracleTrial.Card("Creature",text)).Instructions;
        Assert.All(actions,a=>Assert.Null(a.Interpretation));
        Assert.Contains(actions,a=>a.Code==Op.Unknown);
    }

    [Fact]
    public void SemanticCopyFallbackIsNotTiedToANameRankOrDrawing()
    {
        const string ability="Upon casting your third spell this turn, duplicate it provided it targets a player. Otherwise, gain 5 life and draw two cards.";
        var m=Duel(("Engine",ability,"Creature"),("A","","Artifact"),("B","","Artifact"),("C","","Artifact"));
        var action=Assert.Single(m.Program("Engine")!.Instructions);
        Assert.NotNull(action.Interpretation);
        Assert.Equal(new SpellCopy(CopyGuard.Player,false),action.Plan!.Copy);
        Place(m.You,"Engine",Field);
        foreach(string name in new[]{"A","B","C"})
        {
            Assert.Empty(m.Cast(Place(m.You,name,Hand),0,0));
            if(name=="C"){Assert.Equal(2,m.StackItems.Count);m.Advance();}
            Assert.Single(m.StackItems);m.Advance();
        }
        Assert.Equal((25,2),(m.You.Life,m.You.Hand.Count));
    }
}
