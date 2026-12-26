using DeckLab.Domain;
using DeckLab.Persistence;
using Microsoft.Maui.Controls.Shapes;
using static DeckLab.Client.Words;
using Path=System.IO.Path;

namespace DeckLab.Client;

public partial class MainPage
{
    readonly AnalysisSources sources=new(Path.Combine(FileSystem.AppDataDirectory,"analysis"));
    readonly SemaphoreSlim studyLock=new(1);
    CancellationTokenSource? studySession;
    PlannedCard[] working=[];
    PlannedCard[]? beforeSwap;
    DeckStudy? originalStudy;
    string trial="";
    DeckStudy report=null!;
    Guid? reportId;
    string reportFormat="";
    Round[] past=[];
    int studyPage,comboPage,comboFilter;
    string comboText="";
    bool stockOnly;
    static readonly string[] Pages=["Overview","Mana","Roles","Combo","Inventory","Results","Optimize"];
    static readonly string[] Formats=["commander","standard","modern","pioneer","legacy","vintage","pauper"];
    const string Ice="#EDF4FA",Ash="#AFB7CE",Apricot="#FFB369",Mint="#7CE8C4",Iris="#C0ACFF",Coral="#FF9288";
    static Label Txt(string message,double size=14,string ink=Ice,bool bold=false)=>new()
    {
        Text=message,FontSize=size,TextColor=Color.FromArgb(ink),FontAttributes=bold?FontAttributes.Bold:FontAttributes.None,
        VerticalOptions=LayoutOptions.Center
    };
    static VerticalStackLayout Stack(params View[] children)
    {
        var stack=new VerticalStackLayout{Spacing=7};
        foreach(var child in children) stack.Add(child);
        return stack;
    }
    static Grid Split(View left,View right,bool equal=false)
    {
        var row=new Grid{ColumnSpacing=12,ColumnDefinitions={new ColumnDefinition(GridLength.Star),new ColumnDefinition(equal?GridLength.Star:GridLength.Auto)}};
        row.Add(left);row.Add(right,1);
        return row;
    }
    static Border Block(View body,string tone="#1C1B25")=>new()
    {
        StrokeShape=new RoundRectangle{CornerRadius=14},Padding=new Thickness(16,13),Stroke=Color.FromArgb("#343340"),
        BackgroundColor=Color.FromArgb(tone),Content=body
    };
    static Button Act(string text,Action action,bool current=false)
    {
        var button=new Button{Text=text,FontSize=14,BackgroundColor=Color.FromArgb(current?"#FFB369":"#2B293B"),
            TextColor=Color.FromArgb(current?"#24160B":Ice),FontAttributes=FontAttributes.Bold,CornerRadius=10};
        button.Clicked+=(_,_)=>action();
        return button;
    }
    static string L(string key,params object[] args)=>T("Lab"+key,args);
    static Label Chapter(string text)=>Txt(text,19,Ice,true);
    static View Meter(double ratio,string shade)=>new ProgressBar{Progress=Math.Clamp(ratio,0,1),ProgressColor=Color.FromArgb(shade),BackgroundColor=Color.FromArgb("#3B3948"),HeightRequest=7};
    static string NamesOf(IEnumerable<StudyCard> cards)=>string.Join("   ·   ",cards.Select(c=>(c.Qty>1?c.Qty+" × ":"")+c.Name));
    static View NumberBox(string title,string value,string ink)=>Block(Stack(Txt(title,13,Ash),Txt(value,25,ink,true)));

#if WINDOWS
    // A local text export can open directly in the read-only preview. No import is committed here.
    async Task PreviewArguments(string[] args)
    {
        if(args.Length is 3 or 4 && args[1] is "--deck" or "--list" or "--practice" && CollectionBrowser.Plans(view)
            .FirstOrDefault(s=>s.Deck is Guid id && view.Lists.ContainsKey(id) && s.Name==args[2]) is {} shelf)
        {
            if(args[1]=="--practice") { StartPractice(shelf); return; }
            ViewList(shelf);
            if(args[1]=="--list") return;
            if(args.Length==4) launchLeader=args[3];
            OpenStudy(StudyList,EventArgs.Empty);
            return;
        }
        if(args.Length is not (3 or 4) || args[1]!="--analyse") return;
        try
        {
            var file=new FileInfo(args[2]);
            if(!file.Extension.Equals(".txt",StringComparison.OrdinalIgnoreCase) || file.Length>256000) throw new InvalidDataException();
            var text=await File.ReadAllTextAsync(file.FullName);
            if(!ListImport.Parse(text).Valid) throw new InvalidDataException();
            OpenList(this,EventArgs.Empty);
            preparing=true;
            ListPanel.IsEnabled=false;
            ListName.Text=Path.GetFileNameWithoutExtension(file.Name).Split(" - Deck - ")[^1].Replace("-main","");
            PasteArea.Text=text;
            await PreviewList(text);
            if(args.Length==4 && listCards.All(c=>c.Line.Zone!=DeckZone.Commander))
            {
                var i=Array.FindIndex(listCards,c=>c.Line.Zone==DeckZone.Main && c.Line.Quantity==1 &&
                    c.Line.Name.Equals(args[3],StringComparison.OrdinalIgnoreCase));
                if(i>=0) listCards[i]=listCards[i] with {Line=listCards[i].Line with {Zone=DeckZone.Commander}};
                RenderList();
            }
        }
        catch(Exception) { await DisplayAlertAsync(L("Open"),T("BadList"),T("Ok"));return; }
        finally { preparing=false;ListPanel.IsEnabled=true; }
        OpenStudy(StudyList,EventArgs.Empty);
    }
#endif

    string? launchLeader,solo;
    void UseSolo(PlannedCard selected)
    {
        solo=selected.Line.Name;
        working=working.Select(p=>p.Line.Zone==DeckZone.Commander && p!=selected
            ? p with { Line=p.Line with { Zone=DeckZone.Main } } : p).ToArray();
        focusedCut=null;
    }
    async void OpenStudy(object? sender,EventArgs e)
    {
        if(writing || preparing || StudyPanel.IsVisible) return;
        beforeSwap=null;originalStudy=null;
        focusedCut=null;
        bool fromList=sender==StudyList;
        var shelf=fromList?savedList:scope;
        reportId=shelf?.Deck;
        working=fromList?listCards.ToArray():CollectionBrowser.Find(view,shelf:shelf).Select(c=>
            new PlannedCard(new(c.Name,1,c.SetCode,c.Number,c.Printing?.Finish ?? c.Market?.Finish ?? "",DeckZone.Main),c.Market?.Card,1)).ToArray();
        solo=null;
        if(launchLeader!=null && working.FirstOrDefault(p=>p.Line.Zone==DeckZone.Commander &&
            p.Line.Name.Equals(launchLeader,StringComparison.OrdinalIgnoreCase)) is {} selected) UseSolo(selected);
        launchLeader=null;
        reportFormat=view.Decks.FirstOrDefault(d=>d.Id==reportId)?.Format.ToLowerInvariant() ?? "";
        if(working.Any(c=>c.Line.Zone==DeckZone.Commander) || reportFormat.Contains("commander") || reportFormat=="edh") reportFormat="commander";
        if(!Formats.Contains(reportFormat)) reportFormat="";
        StudyHeading.Text=shelf?.Name ?? (string.IsNullOrWhiteSpace(ListName.Text)?L("Open"):ListName.Text);
        StudyPanel.IsVisible=true;
        studyPage=comboFilter=comboPage=0;
        comboText="";
        stockOnly=false;
        await BuildStudy(false);
    }
    async void ReloadStudy(object? sender,EventArgs e)=>await BuildStudy(true);
    void CloseStudy(object? sender,EventArgs e)
    {
        studySession?.Cancel();
        studySession=null;
        StudyPanel.IsVisible=false;
        StudyBody.Clear();StudyTabs.Clear();
    }
    async Task BuildStudy(bool refresh)
    {
        studySession?.Cancel();
        using var session=new CancellationTokenSource();
        studySession=session;
        var ct=session.Token;
        StudyLeader.IsEnabled=StudyRefresh.IsEnabled=false;
        StudyTabs.Clear();StudyBody.Clear();
        var indicator=new ActivityIndicator{IsRunning=true,Color=Color.FromArgb(Apricot)};
        StudyBody.Add(Block(Stack(indicator,Chapter(L("Loading")),Txt(L("LoadHint"),14,Ash))));
        StudyNote.Text=L("ReadOnly");
        var deck=reportId;
        var input=working;
        var copies=view.Copies;
        try
        {
            await studyLock.WaitAsync(ct);
            bool complete;
            try
            {
                complete=await Task.Run(()=>sources.Load(refresh,ct),ct);
                ct.ThrowIfCancellationRequested();
                past=deck==null?[]:await Task.Run(()=>journal.History().ToArray(),ct);
                var next=await Task.Run(()=>new DeckStudy(input,sources.Cards,sources.Recipes,copies,deck,past),ct);
                if(indexedCards!=sources.Cards)
                {
                    advisor=await Task.Run(()=>new DeckAdvisor(sources.Cards.Values,ct),ct);
                    indexedCards=sources.Cards;
                }
                try { offers=await Task.Run(()=>catalog.LowestPrices(ct),ct); }
                catch(Exception ex) when(!ct.IsCancellationRequested)
                {
                    System.Diagnostics.Debug.WriteLine(ex);
                    offers=new Dictionary<string,Offer>();
                }
                ct.ThrowIfCancellationRequested();
                report=next;
            }
            finally { studyLock.Release(); }
            string Date(DateTime? d)=>d?.ToString("yyyy-MM-dd") ?? "—";
            StudyNote.Text=(complete?"":L("Partial")+"  ")+L("Source",Date(sources.OracleDate),Date(sources.SpellbookDate),sources.Recipes.Length);
            StudyLeader.IsEnabled=StudyRefresh.IsEnabled=beforeSwap==null;
            ShowStudy(studyPage);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) {}
        catch(Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if(!ct.IsCancellationRequested) { StudyBody.Clear();StudyBody.Add(Txt(L("Failed"),16,Coral)); }
        }
        finally
        {
            if(studySession==session){StudyRefresh.IsEnabled=beforeSwap==null;studySession=null;}
        }
    }
    async void SetLeader(object? sender,EventArgs e)
    {
        var choices=working.Where(p=>p.Line.Quantity==1 && p.Line.Zone is DeckZone.Main or DeckZone.Commander).ToArray();
        var options=choices.Select((p,i)=>$"{i+1}.  {(p.Line.Zone==DeckZone.Commander?"✓  ":"")}{p.Line.Name}").ToArray();
        var value=await DisplayActionSheetAsync(L("Pick"),T("Cancel"),null,options);
        int at=Array.IndexOf(options,value);
        if(at<0) return;
        var pick=choices[at];
        solo=null;
        var zone=pick.Line.Zone==DeckZone.Commander ? DeckZone.Main:DeckZone.Commander;
        working=working.Select(p=>ReferenceEquals(p,pick)?p with {Line=p.Line with {Zone=zone}}:p).ToArray();
        if(zone==DeckZone.Commander) reportFormat="commander";
        comboPage=0;
        await BuildStudy(false);
    }
    void ShowStudy(int page)
    {
        studyPage=page;
        StudyBody.Clear();StudyTabs.Clear();
        foreach(var i in new[]{0,6,1,2,3,4,5})
            StudyTabs.Add(Act(L(Pages[i]),()=>ShowStudy(i),page==i));
        if(originalStudy is {} baseline)
        {
            string Avg(DeckStudy d)=>d.Values.Length==0?"—":d.Values.Average().ToString("N2");
            int Full(DeckStudy d)=>d.Combos.Count(c=>c.Missing.Length==0);
            StudyBody.Add(Block(Split(Stack(Txt(L("Trial",trial),16,Apricot,true),
                Txt(L("Delta",Avg(baseline),Avg(report),baseline.Lands,report.Lands,Full(baseline),Full(report))),
                Txt(L("PowerDelta",PowerLine(baseline),PowerLine(report)),14,Mint)),
                Act(L("UndoTrial"),ResetTrial)),"#332432"));
        }
        if(report.Size==0) StudyBody.Add(Txt(L("Empty"),16,Apricot));
        else
        {
            if(report.Unknown>0) StudyBody.Add(Txt(L("Unknown",report.Unknown,string.Join(", ",report.Cards.Where(c=>c.Card?.Value==null).Select(c=>c.Name).Take(5))),14,Coral));
            switch(page)
            {
                case 0: OverviewStudy();break;
                case 1: ManaStudy();break;
                case 2: RoleStudy();break;
                case 3: ComboStudy();break;
                case 4: InventoryStudy();break;
                case 5: ResultsStudy();break;
                case 6: OptimizeStudy();break;
            }
        }
        _=StudyScroll.ScrollToAsync(0,0,false);
    }

    void ResetTrial()
    {
        if(originalStudy==null || beforeSwap==null) return;
        report=originalStudy;working=beforeSwap;
        originalStudy=null;beforeSwap=null;
        StudyLeader.IsEnabled=StudyRefresh.IsEnabled=true;
        comboPage=0;comboText="";
        ShowStudy(returnPage);
    }

    async void TestSwap(string add,PlannedCard? target=null)
    {
        if(beforeSwap!=null || studySession!=null) return;
        var candidates=working.Where(c=>c.Line.Zone==DeckZone.Main).OrderBy(c=>c.Line.Name).ToArray();
        var labels=candidates.Select((c,i)=>$"{i+1}.  {c.Line.Name}  ·  {c.Line.Code} {c.Line.Number}").ToArray();
        int index=target==null ? Array.IndexOf(labels,await DisplayActionSheetAsync(L("SwapPick",add),T("Cancel"),null,labels))
            : Array.FindIndex(candidates,p=>ReferenceEquals(p,target));
        if(index<0 || !StudyPanel.IsVisible) return;
        var cut=candidates[index];
        var plan=working.Where(p=>!ReferenceEquals(p,cut)).ToList();
        if(cut.Line.Quantity>1) plan.Add(cut with {Line=cut.Line with {Quantity=cut.Line.Quantity-1}});
        plan.Add(new PlannedCard(new(add,1,"","","nonfoil",DeckZone.Main),null,Math.Min(1,report.Stock.GetValueOrDefault(add))));
        beforeSwap=working;originalStudy=report;
        returnPage=studyPage;
        working=plan.ToArray();
        trial=cut.Line.Name+"   →   "+add;
        comboPage=studyPage=0;comboText="";comboFilter=0;stockOnly=false;
        await BuildStudy(false);
    }

    void OverviewStudy()
    {
        var r=report;
        var leader=r.Leaders.FirstOrDefault();
        var hero=Stack(Txt(L("Analysis"),11,Apricot,true),Txt(leader==null?L("NoLeader"):NamesOf(r.Leaders),22,Ice,true),
            Txt(L("Zones",r.Library,r.Size-r.Library,r.Sideboard,r.Maybe),14,Ash));
        if(leader==null && r.Size==100) hero.Add(Txt(L("LeaderHint"),14,Apricot));
        if(solo!=null) hero.Add(Txt(L("SoloNote",solo),14,Apricot));
        if(r.Leaders.Length>2 && beforeSwap==null)
        {
            hero.Add(Txt(L("TooMany"),14,Coral));
            hero.Add(Act(L("OnlyFirst",leader!.Name),async ()=>{
                UseSolo(leader.Plan);
                await BuildStudy(false);
            }));
        }
        var url=leader?.Plan.Print?.Front ?? leader?.Card?.Image;
        StudyBody.Add(Block(url==null?hero:Split(hero,new CardPhoto{Url=url,HeightRequest=110,WidthRequest=80}),"#242036"));
        PowerStudy();
        var metrics=Split(NumberBox(L("Size"),r.Size.ToString(),Ice),NumberBox(L("Lands"),r.Lands.ToString(),Mint),true);
        var other=Split(NumberBox(L("Average"),r.Values.Length>0?r.Values.Average().ToString("N2"):"—",Iris),
            NumberBox(L("Complete"),sources.Recipes.Length==0?"—":r.Combos.Count(c=>c.Missing.Length==0).ToString(),Apricot),true);
        if(Width>=780) StudyBody.Add(Split(metrics,other,true));else {StudyBody.Add(metrics);StudyBody.Add(other);}
        var checks=Stack(Chapter(L("Checks")));
        var selector=new Picker{Title=L("Format"),ItemsSource=new[]{L("Any")}.Concat(Formats.Select(x=>x.ToUpperInvariant())).ToList(),
            SelectedIndex=Array.IndexOf(Formats,reportFormat)+1,TextColor=Color.FromArgb(Ice)};
        selector.SelectedIndexChanged+=(_,_)=>{
            int index=selector.SelectedIndex;
            if(index<0 || selector.Parent==null) return;
            reportFormat=index==0?"":Formats[index-1];ShowStudy(0);
        };
        checks.Add(selector);
        void Issue(string text)=>checks.Add(Txt("•  "+text,14,Apricot));
        if(reportFormat!="")
        {
            var commander=reportFormat=="commander";
            if(commander && r.Size!=100 || !commander && r.Size<60) Issue(L("SizeFault",r.Size,commander?"100":"60+"));
            if(commander && r.Leaders.Length is not (1 or 2)) Issue(L("LeaderFault"));
            if(!commander && r.Sideboard>15) Issue(L("SideFault"));
            if(commander && r.Sideboard>0) Issue(L("SideNote"));
            var pool=r.Cards.AsEnumerable();
            if(!commander) pool=pool.Concat(working.Where(p=>p.Line.Zone is DeckZone.Sideboard or DeckZone.Companion)
                .Select(p=>new StudyCard(p,sources.Cards.GetValueOrDefault(DeckStudy.Canonical(p.Print?.Name??p.Line.Name)))));
            foreach(var group in pool.GroupBy(c=>c.Name,StringComparer.OrdinalIgnoreCase))
            {
                var a=group.First().Card;
                if(a==null) continue;
                var status=a.Legalities.GetValueOrDefault(reportFormat);
                if(status!="legal" && status!="restricted") Issue(group.Key+" · "+(status??"—"));
                if(!a.Repeatable && group.Sum(c=>c.Qty)>(commander || status=="restricted"?1:4)) Issue(L("Duplicate",group.Key));
                if(commander && r.Identity!=null && a.Identity.Except(r.Identity).Any()) Issue(L("OffColor",group.Key));
            }
        }
        checks.Add(Txt(L("Caveat"),12,Ash));
        var alerts=Stack(Chapter(L("NextSteps")));
        if(r.Unknown==0 && r.Library>=7)
        {
            var good=DrawOdds.Chance(r.Library,r.Lands,7,2,4);
            alerts.Add(Txt(L("Keep",good),16,Mint,true));alerts.Add(Meter(good,Mint));
            foreach(var name in new[]{"Ramp","Draw","Remove"})
            {
                int n=r.Roles[name].Where(c=>!c.Commander).Sum(c=>c.Qty);
                alerts.Add(Txt(L("RoleOdds",L(name),n,DrawOdds.Chance(r.Library,n,7,1,7))));
            }
        }
        else alerts.Add(Txt(L("NoOdds"),14,Ash));
        alerts.Add(Txt(L("StockHint",r.Missing.Values.Sum()),14,Apricot));
        alerts.Add(Act(L("Explore"),()=>ShowStudy(1)));
        if(Width>=820) StudyBody.Add(Split(Block(alerts),Block(checks),true));
        else {StudyBody.Add(Block(alerts));StudyBody.Add(Block(checks));}
    }
    void ManaStudy()
    {
        var r=report;
        var chart=Stack(Chapter(L("Curve")),Txt(L("Legend"),13,Iris));
        int peak=r.Curve.Select(b=>b.Permanents+b.Spells).DefaultIfEmpty(1).Max();
        foreach(int i in Enumerable.Range(0,8))
        {
            var bin=r.Curve.FirstOrDefault(b=>b.Mana==i)??new(i,0,0);
            int n=bin.Permanents+bin.Spells;
            var bar=new Grid{HeightRequest=15,ColumnDefinitions={
                new ColumnDefinition(new GridLength(bin.Permanents,GridUnitType.Star)),
                new ColumnDefinition(new GridLength(bin.Spells,GridUnitType.Star)),
                new ColumnDefinition(new GridLength(peak-n,GridUnitType.Star))}};
            bar.Add(new BoxView{Color=Color.FromArgb(Iris)});
            bar.Add(new BoxView{Color=Color.FromArgb(Apricot)},1);
            bar.Add(new BoxView{Color=Color.FromArgb("#353345")},2);
            var amount=Txt($"{n}   ({bin.Permanents} + {bin.Spells})",13);
            amount.WidthRequest=95;
            var row=new Grid{ColumnSpacing=8,ColumnDefinitions={new ColumnDefinition(32),new ColumnDefinition(GridLength.Star),new ColumnDefinition(100)}};
            row.Add(Txt(i==7?"7+":i.ToString(),14,Ice,true));row.Add(bar,1);row.Add(amount,2);chart.Add(row);
        }
        if(r.Values.Length>0)
            chart.Add(Txt(L("CurveData",r.Values.Sum(),r.Values.Average(),r.Median,r.Values.Sum()/r.Size),14,Mint));
        var colors=Stack(Chapter(L("Balance")),Txt(L("BalanceHint"),13,Ash));
        foreach(var m in r.Mana.Where(m=>m.Cost>0 || m.Color=='C'))
        {
            var shade=m.Color switch{'B'=>Iris,'G'=>Mint,'U'=>"#73BBFA",'W'=>"#FFE7B7",'R'=>Coral,_=>Ash};
            colors.Add(Txt(L("ColorRow",L("Color"+m.Color),m.Cost,m.Sources,m.Lands),15,shade,true));
            colors.Add(Meter((double)m.Lands/Math.Max(1,r.Lands),shade));
            if(r.Library>=7 && r.Unknown==0)
                colors.Add(Txt(L("Access",DrawOdds.Chance(r.Library,m.Lands,7,1,7)),13,Ash));
            var producers=r.Cards.Where(c=>!c.Commander && c.Card?.Produces.Contains(m.Color)==true).ToArray();
            if(producers.Length>0) colors.Add(Fold(L("ProducerList",L("Color"+m.Color)),NamesOf(producers),shade));
        }
        if(Width>=820) StudyBody.Add(Split(Block(chart),Block(colors),true));
        else {StudyBody.Add(Block(chart));StudyBody.Add(Block(colors));}
        if(r.Library<7 || r.Unknown!=0){ StudyBody.Add(Txt(L("NoOdds"),14,Apricot));return; }
        var odds=Stack(Chapter(L("Odds")),Txt(L("OddsHint"),13,Ash));
        var turn=new Picker{ItemsSource=Enumerable.Range(1,10).Select(n=>L("Turn",n)).ToList(),SelectedIndex=2,TextColor=Color.FromArgb(Ice)};
        var draw=new Switch{IsToggled=r.Leaders.Length>0};
        var variation=new Picker{ItemsSource=Enumerable.Range(-3,7).Select(n=>L("Change",n.ToString("+0;-0;0"))).ToList(),SelectedIndex=3,TextColor=Color.FromArgb(Ice)};
        odds.Add(Split(Split(turn,variation,true),Split(Txt(L("DrawFirst"),13),draw),true));
        var outcome=Stack();
        void Update()
        {
            if(turn.SelectedIndex<0 || variation.SelectedIndex<0) return;
            int t=turn.SelectedIndex+1,k=Math.Clamp(r.Lands+variation.SelectedIndex-3,0,r.Library);
            int seen=Math.Min(r.Library,6+t+(draw.IsToggled?1:0));
            double Good(int lands)=>DrawOdds.Chance(r.Library,lands,seen,t,seen);
            outcome.Clear();
            outcome.Add(Txt(L("Hit",t,seen,k,Good(k),Good(r.Lands)),17,Mint,true));
            outcome.Add(Meter(Good(k),Mint));
            outcome.Add(Txt(L("FirstHand",DrawOdds.Chance(r.Library,k,7,0,1),DrawOdds.Chance(r.Library,k,7,2,4),DrawOdds.Chance(r.Library,k,7,5,7))));
        }
        turn.SelectedIndexChanged+=(_,_)=>Update();variation.SelectedIndexChanged+=(_,_)=>Update();draw.Toggled+=(_,_)=>Update();
        Update();odds.Add(outcome);
        StudyBody.Add(Block(odds));
    }

    static View Fold(string title,string text,string shade=Iris)
    {
        var content=Txt(text,14,Ash);
        content.IsVisible=false;
        var toggle=Act("＋  "+title,()=>{});
        toggle.TextColor=Color.FromArgb(shade);
        toggle.Clicked+=(_,_)=>{content.IsVisible=!content.IsVisible;toggle.Text=(content.IsVisible?"−  ":"＋  ")+title;};
        return Stack(toggle,content);
    }
    void RoleStudy()
    {
        var r=report;
        StudyBody.Add(Chapter(L("Profile")));
        StudyBody.Add(Txt(L("Heuristic"),14,Ash));
        var roles=Stack();
        foreach(var role in r.Roles.OrderByDescending(p=>p.Value.Sum(c=>c.Qty)))
        {
            int n=role.Value.Sum(c=>c.Qty);
            if(n==0) continue;
            roles.Add(Fold(L(role.Key)+"    ·    "+n,NamesOf(role.Value),Mint));
        }
        var types=Stack(Chapter(L("Types")));
        foreach(var g in r.Cards.Where(c=>c.Card!=null).GroupBy(c=>c.Card!.Type.Split(" // ")[0].Split(" — ")[0]).OrderByDescending(g=>g.Sum(c=>c.Qty)))
            types.Add(Fold(g.Key+"   ·   "+g.Sum(c=>c.Qty),NamesOf(g)));
        foreach(var pair in new[]{("LifeGain","Drain"),("Death","Sacrifice"),("Tokens","Sacrifice"),("Grave","Sacrifice")})
        {
            var a=r.Roles[pair.Item1];var b=r.Roles[pair.Item2];
            if(a.Length==0 || b.Length==0 || a.Union(b).Count()<2) continue;
            types.Add(Txt(L(pair.Item1)+"  ×  "+L(pair.Item2),15,Apricot,true));
            var example=(from left in a from right in b where left.Name!=right.Name select (left.Name,Other:right.Name)).FirstOrDefault();
            if(example.Name!=null) types.Add(Txt(L("Examples",example.Name,example.Other),14,Ash));
        }
        if(Width>=740) StudyBody.Add(Split(Block(roles),Block(types),true));
        else {StudyBody.Add(Block(roles));StudyBody.Add(Block(types));}
    }

    void ComboStudy()
    {
        if(sources.Recipes.Length==0){StudyBody.Add(Txt(L("NoData"),15,Coral));return;}
        var r=report;
        var filters=new HorizontalStackLayout{Spacing=6};
        for(int i=0;i<=2;i++)
        {
            int n=i;
            filters.Add(Act(L("Gap"+i)+"   "+r.Combos.Count(x=>x.Missing.Length==n),()=>{comboFilter=n;comboPage=0;ShowStudy(3);},comboFilter==n));
        }
        filters.Add(Act(L("OpenSlots",r.OpenRecipes.Length),()=>{comboFilter=3;comboPage=0;stockOnly=false;ShowStudy(3);},comboFilter==3));
        StudyBody.Add(new ScrollView{Orientation=ScrollOrientation.Horizontal,Content=filters});
        var search=new Entry{Text=comboText,Placeholder=L("Search"),ClearButtonVisibility=ClearButtonVisibility.WhileEditing};
        var stock=new Switch{IsToggled=stockOnly};
        StudyBody.Add(Split(search,new HorizontalStackLayout{Spacing=10,Children={Txt(L("OnlyOwned"),13,Ash),stock}}));
        stock.IsEnabled=comboFilter!=3;
        StudyBody.Add(Txt(L(comboFilter==3?"SlotHint":"ComboHint"),12,Ash));
        var results=Stack();
        void Display()
        {
            results.Clear();
            var hits=(comboFilter==3?r.OpenRecipes:r.Combos).Where(x=>(comboFilter==3 || x.Missing.Length==comboFilter) && (!stockOnly || x.InStock) &&
                (x.Combo.Parts.Any(p=>p.Name.Contains(comboText,StringComparison.OrdinalIgnoreCase)) ||
                 x.Combo.Slots.Any(s=>s.Contains(comboText,StringComparison.OrdinalIgnoreCase)) ||
                 x.Combo.Outcome.Contains(comboText,StringComparison.OrdinalIgnoreCase))).ToArray();
            const int perPage=8;
            int pages=Math.Max(1,(hits.Length+perPage-1)/perPage);
            comboPage=Math.Clamp(comboPage,0,pages-1);
            var prev=Act("‹",()=>{comboPage--;Display();});
            var next=Act("›",()=>{comboPage++;Display();});
            prev.IsEnabled=comboPage>0;next.IsEnabled=comboPage<pages-1;
            results.Add(Split(Txt(L("Page",hits.Length,comboPage+1,pages),14,Ash),
                new HorizontalStackLayout{Spacing=6,Children={prev,next}}));
            var blocks=new List<View>();
            foreach(var hit in hits.Skip(comboPage*perPage).Take(perPage))
            {
                var combo=hit.Combo;
                var title=hit.Missing.Length==0?L(comboFilter==3?"CheckSlots":"Complete"):L(hit.InStock?"Available":"Need",string.Join(" + ",hit.Missing));
                var body=Stack(Txt(title,13,hit.Missing.Length==0||hit.InStock?Mint:Apricot,true));
                var gallery=new HorizontalStackLayout{Spacing=6};
                foreach(var part in combo.Parts)
                {
                    var image=r.Cards.FirstOrDefault(c=>c.Name==part.Name)?.Plan.Print?.Front ?? sources.Cards.GetValueOrDefault(part.Name)?.Image;
                    if(image!=null) gallery.Add(new CardPhoto{Url=image,HeightRequest=124,WidthRequest=89,Opacity=hit.Missing.Contains(part.Name)?.62:1});
                }
                if(gallery.Count>0) body.Add(new ScrollView{Orientation=ScrollOrientation.Horizontal,Content=gallery});
                body.Add(Txt(string.Join("  +  ",combo.Parts.Select(p=>(p.Quantity>1?p.Quantity+" × ":"")+p.Name)),16,Ice,true));
                if(combo.Slots.Length>0) body.Add(Txt(L("Slots",string.Join(" + ",combo.Slots)),14,Apricot));
                body.Add(Txt(combo.Outcome,13,Iris));
                if(combo.Requirements!="") body.Add(Txt(combo.Requirements,13,Ash));
                var zones=combo.Parts.Select(p=>p.Name+"  ·  "+string.Join(" / ",p.Location.Select(ch=>L("Loc"+ch)))+
                    (p.Commander?"  ·  "+T("Commander"):""));
                body.Add(Fold(L("Steps"),string.Join("\n",zones)+"\n\n"+combo.Steps+"\n\nCommander Spellbook  ·  "+combo.Id));
                blocks.Add(Block(body));
            }
            int cols=Width>=900?2:1;
            for(int i=0;i<blocks.Count;i+=cols)
                results.Add(cols==2 && i+1<blocks.Count?Split(blocks[i],blocks[i+1],true):blocks[i]);
        }
        search.Completed+=(_,_)=>{comboText=search.Text?.Trim()??"";comboPage=0;Display();};
        search.TextChanged+=(_,e)=>{if(string.IsNullOrEmpty(e.NewTextValue) && comboText!=""){comboText="";comboPage=0;Display();}};
        stock.Toggled+=(_,e)=>{stockOnly=e.Value;comboPage=0;Display();};
        StudyBody.Add(results);Display();
    }
    void InventoryStudy()
    {
        var r=report;
        var covered=r.Size-r.Missing.Values.Sum();
        var quotes=r.Cards.Select(c=>(c.Qty,price:edition==null?null:c.Plan.Print?.Quote(edition,c.Plan.Line.Finish).CadCents)).ToArray();
        var priced=quotes.Where(p=>p.price!=null).Sum(p=>p.Qty);
        var amount=priced==0?"—":Money(quotes.Sum(p=>p.Qty*(p.price??0))/100m);
        StudyBody.Add(Split(NumberBox(L("Owned"),$"{covered} / {r.Size}",Mint),NumberBox(L("Price",priced,r.Size),amount,Apricot),true));
        StudyBody.Add(Meter((double)covered/r.Size,Mint));
        StudyBody.Add(Txt(L("StockMethod"),14,Ash));
        var byName=r.Combos.Where(x=>x.Missing.Length==1).GroupBy(x=>x.Missing[0]).OrderByDescending(g=>g.First().InStock).ThenByDescending(g=>g.Count()).ToArray();
        if(byName.Length>0)
        {
            var suggestions=Stack(Chapter(L("Shortlist")),Txt(L("SuggestionHint"),13,Ash));
            foreach(var g in byName.Take(8))
            {
                var actions=new HorizontalStackLayout{Spacing=6};
                actions.Add(Act(L("Unlock",g.Count()),()=>{comboText=g.Key;comboFilter=1;comboPage=0;stockOnly=false;ShowStudy(3);}));
                if(beforeSwap==null && sources.Cards.ContainsKey(g.Key) && working.Any(p=>p.Line.Zone==DeckZone.Main))
                    actions.Add(Act(L("Swap"),()=>TestSwap(g.Key)));
                suggestions.Add(Split(Txt(g.Key+(g.First().InStock?"  ✓":""),15,g.First().InStock?Mint:Ice),actions));
            }
            StudyBody.Add(Block(suggestions));
        }
        if(r.Missing.Count>0)
        {
            var list=string.Join("\n",r.Missing.OrderBy(p=>p.Key).Select(p=>$"{p.Value} {p.Key}"));
            var copy=Act(L("Copy"),()=>{});
            copy.Clicked+=async(_,_)=>{try{await Clipboard.Default.SetTextAsync(list);copy.Text=L("Copied");}catch{copy.Text=L("Failed");}};
            StudyBody.Add(Block(Stack(Split(Chapter(L("Missing")),copy),Txt(list,14,Ash))));
        }
    }
    void ResultsStudy()
    {
        StudyBody.Add(Chapter(L("Results")));
        StudyBody.Add(Txt(L("RecordHint"),14,Ash));
        if(report.History.Length==0) StudyBody.Add(Block(Txt(L(reportId==null?"Preview":"NoGames"))));
        foreach(var row in report.History)
        {
            var win=(double)row.Wins/row.Games;
            StudyBody.Add(Block(Stack(Split(Chapter(row.Key.StartsWith("vs ")?row.Key:L(row.Key)),Txt(win.ToString("P1"),21,Mint,true)),
                Meter(win,Mint),Txt(L("Record",row.Games,row.Wins,row.Games-row.Wins-row.Draws,row.Draws),14,Ash))));
        }
    }
}
