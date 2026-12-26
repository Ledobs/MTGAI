using System.Text.RegularExpressions;

namespace DeckLab.Domain;

// One tap can pay for ONE of the alternatives, even if several lines use the same color.
public sealed record ManaMode(string Colors,int Damage=0,int PayLife=0,bool Commander=false)
{
    static readonly Regex Production=new(
        @"^\{T\}(?:, Pay ([1-9]) life)?: Add ((?:\{[WUBRGC]\}(?:(?:, \{[WUBRGC]\}){1,4}, or \{[WUBRGC]\}| or \{[WUBRGC]\})?|\{C\}\{C\}|one mana of any color(?: in your commander's color identity)?))\.(?: (?:This land|This artifact|This creature|This permanent) deals ([1-9]) damage to you\.)?$");
    public static ManaMode? Read(string text,string name)
    {
        if(!text.StartsWith("{T}")) return null;
        if(name.Length>0) text=text.Replace(". "+name+" deals ",". This permanent deals ");
        var m=Production.Match(text);
        if(!m.Success) return null;
        var output=m.Groups[2].Value;
        string colors=output.StartsWith("one mana")?"WUBRG":string.Concat(output.Where(c=>"WUBRGC".Contains(c)));
        int Amount(int i)=>m.Groups[i].Success?m.Groups[i].Value[0]-'0':0;
        return new(colors,Amount(3),Amount(1),output.Contains("commander's"));
    }
}
public sealed record ManaUse(Guid Source,char Color,int Damage,int PayLife)
{
    public string Consequence=>(PayLife>0?$" · payer {PayLife} PV":"")+(Damage>0?$" · {Damage} damage sur toi":"");
}

// Minimum-cost matching. Reassigning a dual land can free a scarce color without taking damage.
internal static class ManaAssignment
{
    public static int[]? Solve(int[,] costs)
    {
        int n=costs.GetLength(0),m=costs.GetLength(1);
        if(n>m) return null;
        var u=new int[n+1];var v=new int[m+1];
        var match=new int[m+1];var from=new int[m+1];
        const int inf=int.MaxValue/4;
        for(int i=1;i<=n;i++)
        {
            match[0]=i;
            var remaining=Enumerable.Repeat(inf,m+1).ToArray();
            var seen=new bool[m+1];
            int slot=0;
            do
            {
                seen[slot]=true;
                int row=match[slot],delta=inf,next=-1;
                for(int j=1;j<=m;j++)
                {
                    if(seen[j]) continue;
                    int cost=costs[row-1,j-1];
                    if(cost>=0 && cost-u[row]-v[j]<remaining[j])
                    {
                        remaining[j]=cost-u[row]-v[j];
                        from[j]=slot;
                    }
                    if(remaining[j]<delta){delta=remaining[j];next=j;}
                }
                if(next<0) return null;
                for(int j=0;j<=m;j++)
                    if(seen[j]){u[match[j]]+=delta;v[j]-=delta;}
                    else if(remaining[j]!=inf) remaining[j]-=delta;
                slot=next;
            } while(match[slot]!=0);
            do
            {
                int prev=from[slot];match[slot]=match[prev];slot=prev;
            } while(slot!=0);
        }
        var assigned=new int[n];
        for(int j=1;j<=m;j++) if(match[j]>0) assigned[match[j]-1]=j-1;
        return assigned;
    }
}
