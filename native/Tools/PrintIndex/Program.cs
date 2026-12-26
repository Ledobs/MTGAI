using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using DeckLab.Domain;
using DeckLab.Persistence;

if (args.Length<4)
{
    Console.WriteLine("PrintIndex catalog.sqlite SET jpeg-directory output.rpl [test-file ...]");
    return 1;
}

static ScanFrame Read(string file)
{
    using var image=new Bitmap(file);
    var area=new Rectangle(0,0,image.Width,image.Height);
    var data=image.LockBits(area,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
    var pixels=new int[area.Width*area.Height];
    try
    {
        for(int i=0;i<area.Height;i++)
            Marshal.Copy(data.Scan0+i*data.Stride,pixels,i*area.Width,area.Width);
    }
    finally { image.UnlockBits(data); }
    return new ScanFrame(area.Width,area.Height,pixels);
}

var refs=new ScryfallStore(args[0]).InSet(args[1]);
var vision=new CardVision();
foreach(var card in refs)
{
    var path=Path.Combine(args[2],card.Id+".jpg");
    if(File.Exists(path)) vision.AddClassic(card.Id,Read(path));
}
Console.WriteLine($"{vision.Count}/{refs.Count} {args[1]}");
if(vision.Count==0) return 2;
using var output=new MemoryStream();
vision.Save(output);
File.WriteAllText(args[3],Convert.ToBase64String(output.ToArray(),Base64FormattingOptions.InsertLineBreaks));
using(var input=new MemoryStream(Convert.FromBase64String(File.ReadAllText(args[3])))) vision=CardVision.Load(input);
foreach(string file in args.Skip(4))
{
    var frame=Read(file);
    var timer=System.Diagnostics.Stopwatch.StartNew();
    var hit=vision.Find(frame);
    Console.WriteLine($"{Path.GetFileName(file)} {timer.ElapsedMilliseconds} ms {refs.FirstOrDefault(p=>p.Id==hit?.Id)?.Name} {hit}");
}
return 0;
