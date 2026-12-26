using DeckLab.Domain;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class MainPage
{
    Dictionary<string,OracleCard>? indexedCards;
    DeckAdvisor advisor=null!;
    IReadOnlyDictionary<string,Offer> offers=new Dictionary<string,Offer>();
    PlannedCard? focusedCut;
    int returnPage;

    string PowerLine(DeckStudy r)
    {
        var p=DeckPower.Evaluate(r);
        return r.Unknown>0 || sources.Recipes.Length==0?"—":
            p.Score+"/100"+(reportFormat=="commander" && p.Bracket!=null?"   ["+p.Bracket+"]":"");
    }

    void PowerStudy()
    {
        var p=DeckPower.Evaluate(report);
        if(report.Unknown>0 || sources.Recipes.Length==0)
        {
            StudyBody.Add(Block(Txt(L("IncompletePower"),14,Apricot)));
            return;
        }
        bool commander=reportFormat=="commander";
        var score=Stack(Txt(L("Power"),13,Ash),Txt(p.Score+" / 100",28,Mint,true),Meter(p.Score/100d,Mint),
            Fold(L("ExplainScore"),L("Formula",p.Tempo,p.Access,p.Ramp,p.Interaction,p.Impact,p.Combos)));
        var info=Stack(Txt(L("Bracket"),13,Ash));
        if(commander && p.Bracket is int b)
        {
            info.Add(Txt($"[{b}]   "+L("Bracket"+b),23,Apricot,true));
            info.Add(Txt(L("Evidence",p.Changers.Length,p.Fast.Length,p.Pairs.Length),14,Ice));
            var detail=new List<string>();
            void Row(string title,string[] names)
            {
                if(names.Length>0) detail.Add(title+"  ·  "+string.Join(", ",names));
            }
            Row("Game Changers",p.Changers);
            Row(L("Fast"),p.Fast);
            Row(L("Extra"),p.Turns);
            Row(L("Denial"),p.Denial);
            Row(L("Pair"),p.Pairs);
            detail.Add(L("BracketGuide"));
            info.Add(Fold(L("Reasons"),string.Join("\n\n",detail),Apricot));
        }
        else info.Add(Txt(L("BracketNeeds"),14,Ash));
        if(Width>=700) StudyBody.Add(Split(Block(score,"#142927"),Block(info,"#302331"),true));
        else {StudyBody.Add(Block(score));StudyBody.Add(Block(info));}
        StudyBody.Add(Split(Txt(L("Estimate"),13,Ash),Act(L("Optimize"),()=>ShowStudy(6),true)));
    }

    void OptimizeStudy()
    {
        if(reportFormat=="" || reportFormat=="commander" && report.Identity==null)
        {
            StudyBody.Add(Block(Stack(Chapter(L("ChooseFormat")),Txt(L("FormatNeeded")),Act(L("Overview"),()=>ShowStudy(0)))));
            return;
        }
        if(beforeSwap!=null) { StudyBody.Add(Txt(L("EndTrial"),14,Ash));return; }
        var cuts=report.Cards.Where(c=>!c.Commander && c.Card!=null).OrderBy(c=>c.Name).ToArray();
        if(cuts.Length==0){StudyBody.Add(Txt(L("NoData")));return;}
        var preferred=DeckAdvisor.DefaultCut(report)??cuts[0];
        var selected=cuts.FirstOrDefault(c=>ReferenceEquals(c.Plan,focusedCut))??preferred;
        var selector=new Picker{ItemsSource=cuts.Select(c=>c.Name+"   ·   "+c.Plan.Line.Code+" "+c.Plan.Line.Number+
            (report.Missing.ContainsKey(c.Name)?"   ·   "+L("ToBuy"):"")).ToList(),
            SelectedIndex=Array.IndexOf(cuts,selected),TextColor=Color.FromArgb(Ice)};
        var output=Stack();
        StudyBody.Add(Block(Stack(Chapter(L("Cut")),Split(selector,Act(L("AutoCut"),()=>selector.SelectedIndex=Array.IndexOf(cuts,preferred))),
            Txt(L("AutoHint",advisor.Count),13,Ash))));
        StudyBody.Add(output);
        string Price(Offer price)=>Money(price.Cents/100m)+"   ·   "+price.Code.ToUpperInvariant()+" "+price.Number+"   ·   "+T(price.Finish);
        void Display()
        {
            if(selector.SelectedIndex<0) return;
            var cut=cuts[selector.SelectedIndex];
            focusedCut=cut.Plan;
            var choice=advisor.Recommend(report,cut,reportFormat,offers);
            output.Clear();
            var origin=report.Missing.ContainsKey(cut.Name)?choice.Original==null?T("UnknownPrice"):Price(choice.Original):L("OnHand");
            output.Add(Fold(L("Original",cut.Name,origin)+"   ·   "+L("Oracle"),cut.Card!.Text));
            output.Add(Txt(L("Pool",choice.Evaluated,reportFormat.ToUpperInvariant()),13,Ash));
            View Option(Suggestion s,string title,string color)
            {
                var c=s.Card;
                var body=Stack(Txt(title,13,color,true),Txt(c.Name,19,Ice,true),Txt(s.Cost==0?L("OnHand"):
                    s.Price==null?T("UnknownPrice"):Price(s.Price),15,color,true));
                if(c.Image!=null) body.Add(new CardPhoto{Url=c.Image,HeightRequest=212,WidthRequest=152,HorizontalOptions=LayoutOptions.Center});
                body.Add(Txt(c.Type+"  "+c.Cost,13,Ash));
                body.Add(Txt(string.Join("   ·   ",s.Roles.Select(t=>L(t))),14,Iris));
                body.Add(Txt(L("ComboImpact",s.Gains,s.Losses),14,s.Losses>s.Gains?Coral:Mint,true));
                if(s.Partners.Length>0) body.Add(Txt(L("Partners",string.Join("   ·   ",s.Partners)),13,Ash));
                if(s==choice.Budget && choice.Best?.Cost is long high && s.Cost is long low)
                    body.Add(Txt(L("Save",Money((high-low)/100m)),14,Mint,true));
                body.Add(Fold(L("Oracle"),c.Text));
                body.Add(Act(L("TryCut",cut.Name),()=>TestSwap(c.Name,cut.Plan),true));
                return Block(body);
            }
            if(choice.Best is not {} best){output.Add(Txt(L("NoMatch"),15,Apricot));return;}
            var top=Option(best,L("Best"),Apricot);
            var budget=choice.Budget is {} cheaper ? Option(cheaper,L("Budget"),Mint):
                Block(Stack(Chapter(L("Budget")),Txt(L(best.Cost==0?"AlreadyFree":best.Cost==null?"NoPrice":"NoBudget"),14,Ash)));
            if(Width>=730) output.Add(Split(top,budget,true));else {output.Add(top);output.Add(budget);}
            if(choice.Owned is {} owned) output.Add(Option(owned,L("CollectionPick"),Iris));
            output.Add(Txt(L("PriceBasis",edition?.AsOf.ToString("yyyy-MM-dd")??"—"),13,Ash));
        }
        selector.SelectedIndexChanged+=(_,_)=>Display();
        Display();
    }
}
