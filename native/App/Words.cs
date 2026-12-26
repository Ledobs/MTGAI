using System.Globalization;
using System.Resources;
namespace DeckLab.Client;

public static class Words
{
    static readonly ResourceManager Strings = new("DeckLab.Client.Words", typeof(Words).Assembly);
    public static string T(string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Strings.GetString(key) ?? key, args);
}

[ContentProperty(nameof(Key))]
public sealed class TextExtension : IMarkupExtension<string>
{
    public string Key { get; set; } = "";
    public string ProvideValue(IServiceProvider services) => Words.T(Key);
    object IMarkupExtension.ProvideValue(IServiceProvider services) => ProvideValue(services);
}
