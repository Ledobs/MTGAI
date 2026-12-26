using System.Text.RegularExpressions;

namespace DeckLab.Domain;

// The condition belongs to the targeted spell. Its controller chooses during resolution.
public sealed record CounterRule(string Types,string? Payment)
{
    const string TypeWord="artifact|battle|creature|enchantment|instant|planeswalker|sorcery";
    static readonly Regex Syntax=new(@"^Counter target (?:(non(?:"+TypeWord+")|(?:"+TypeWord+")(?: or (?:"+TypeWord+@"))?) )?spell(?: unless its controller pays ((?:\{(?:[1-9][0-9]?|[WUBRGC])\})+))?\.$");
    public static CounterRule? Read(string text)=>Syntax.Match(text) is {Success:true} m?
        new(m.Groups[1].Value,m.Groups[2].Success?m.Groups[2].Value:null):null;
    public bool Accepts(string type)
    {
        var words=type.Split(' ');
        bool Has(string part)=>words.Contains(part,StringComparer.OrdinalIgnoreCase);
        return Types=="" || (Types.StartsWith("non")?!Has(Types[3..]):Types.Split(" or ").Any(Has));
    }
}

public sealed partial class TrainingMatch
{
    StackItem CounterTarget(StackItem item)=>stack.Single(i=>i.Spell && i.Source.Id==item.Target);
    PaymentPlan? CounterCost(StackItem item,StackItem spell,Guid[]? selected=null)=>
        item.Effect.Counter?.Payment is {} cost?
            Payment(Side(spell.Human),spell.Source,selected,ability:true,activation:cost):null;

    public PaymentPlan? CounterProposal(Guid[]? sources=null)=>Choice==Decision.CounterPayment?
        CounterCost(stack[^1],CounterTarget(stack[^1]),sources):null;

    public string CounterPay(bool accept,Guid[]? sources=null)
    {
        if(Choice!=Decision.CounterPayment) return Refuse("Cannot","608.2");
        var plan=accept?CounterProposal(sources):null;
        if(accept && plan==null) return Refuse("NeedMana","608.2");
        Remember("le paiement proposé par "+stack[^1].Source.Copy.Name);
        Choice=Decision.None;
        FinishCounter(stack[^1],CounterTarget(stack[^1]),plan);
        Pump();return "";
    }
    void ResolveCounter(StackItem item)
    {
        var spell=CounterTarget(item);
        var payment=CounterCost(item,spell);
        if(payment!=null && spell.Human){Choice=Decision.CounterPayment;return;}
        FinishCounter(item,spell,payment!=null && payment.LifeLoss<Bot.Life?payment:null);
    }
    void FinishCounter(StackItem item,StackItem spell,PaymentPlan? payment)
    {
        var payer=Side(spell.Human);
        if(payment==null)
        {
            stack.Remove(spell);
            if(!spell.IsCopy) ToGrave(payer,spell.Source);
            Trace("Counter spell · "+spell.Source.Copy.Name,"701.6",oracle:item.Effect.Clause);
        }
        else
        {
            Spend(payer,payment);
            Trace(Who(spell.Human)+" · "+payment.Cost+" payé · "+spell.Source.Copy.Name+" reste sur le Stack",
                "608.2",oracle:item.Effect.Clause);
        }
        stack.Remove(item);
        ToGrave(Side(item.Human),item.Source);
    }
}
