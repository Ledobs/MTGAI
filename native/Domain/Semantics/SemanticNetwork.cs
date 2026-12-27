using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckLab.Domain;

internal sealed record RoleModel(string[] Words,string[] Roles,int Hidden,float[] A,float[] B);
[JsonSerializable(typeof(RoleModel))]
internal partial class RoleJson:JsonSerializerContext {}

internal readonly record struct Meaning(string Word,string Role,int Number,float Score);

// The trained contextual model only predicts semantic roles. No model output
// is interpreted as code or permitted to change the game state.
internal static class SemanticNetwork
{
    sealed class Network
    {
        internal readonly RoleModel Model;
        internal readonly Dictionary<string,int> Vocabulary;
        public Network(string key)
        {
            Model=Load(key);
            Vocabulary=Model.Words.Select((w,i)=>(w,i)).ToDictionary(p=>p.w,p=>p.i);
        }
    }
    static readonly Network Events=new("DeckLab.MtgRoles"), Resources=new("DeckLab.ResourceRoles");
    static readonly string[] Counts=["","one","two","three","four","five","six","seven","eight","nine","ten"];
    static readonly string[] Ranks=["","first","second","third","fourth","fifth","sixth","seventh","eighth","ninth","tenth"];
    static RoleModel Load(string key)
    {
        using var input=typeof(RoleModel).Assembly.GetManifestResourceStream(key)!;
        using var reader=new StreamReader(input);
        using var data=new MemoryStream(Convert.FromBase64String(reader.ReadToEnd()));
        using var stream=new GZipStream(data,CompressionMode.Decompress);
        return JsonSerializer.Deserialize(stream,RoleJson.Default.RoleModel)!;
    }

    internal static Meaning[]? Read(string text,bool resource=false)
    {
        var network=resource?Resources:Events;
        var words=text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(words.Length is 0 or >48) return null;
        var ids=new int[words.Length];
        var values=new int[words.Length];
        for(int i=0;i<words.Length;i++)
        {
            string word=words[i];
            if(!word.All(c=>char.IsAsciiLetterOrDigit(c) || c=='\'')) return null;
            int rank=Array.IndexOf(Ranks,word);
            int count=int.TryParse(word,out int n)?n:Array.IndexOf(Counts,word);
            values[i]=Math.Max(rank,count);
            if(!network.Vocabulary.TryGetValue(rank>0?"@":count is >0 and <=100?"#":word,out ids[i])) return null;
        }
        var result=new Meaning[words.Length];
        var m=network.Model;
        Span<float> h=stackalloc float[m.Hidden], logits=stackalloc float[m.Roles.Length];
        for(int i=0;i<words.Length;i++)
        {
            h.Clear();logits.Clear();
            for(int j=Math.Max(0,i-2);j<=Math.Min(i+2,words.Length-1);j++)
            {
                int offset=((j-i+2)*m.Words.Length+ids[j])*h.Length;
                for(int k=0;k<h.Length;k++) h[k]+=m.A[offset+k]*(j==i?2:1);
            }
            for(int k=0;k<h.Length;k++)
            {
                float value=MathF.Tanh(h[k]);
                for(int j=0;j<logits.Length;j++) logits[j]+=m.B[k*logits.Length+j]*value;
            }
            int best=0;
            for(int j=1;j<logits.Length;j++) if(logits[j]>logits[best]) best=j;
            float sum=0;
            foreach(float l in logits) sum+=MathF.Exp(l-logits[best]);
            if(!float.IsFinite(sum) || 1/sum<.80f) return null;
            result[i]=new(words[i],m.Roles[best],values[i],1/sum);
        }
        return result;
    }
}
