namespace DeckLab.Domain;

public sealed record PrintRef(Guid Id, string Finish)
{
    public bool IsValid => Id != Guid.Empty && Finish is "nonfoil" or "foil" or "etched";
}

public sealed record ExchangeRate(DateOnly Date, decimal CadPerUsd);
public sealed record CatalogInfo(DateTimeOffset AsOf, ExchangeRate? Rate, int Count)
{
    public bool Stale => DateTimeOffset.UtcNow - AsOf >= TimeSpan.FromHours(24);
}

public sealed record CardQuote(Printing Card, string? Finish, decimal? Usd, CatalogInfo Source)
{
    public long? CadCents => Usd is decimal usd && Source.Rate is { CadPerUsd: > 0 } fx
        ? checked((long)decimal.Round(usd * fx.CadPerUsd * 100, 0, MidpointRounding.AwayFromZero)) : null;
}

public sealed record Printing(Guid Id, string Name, string Code, string SetName, string Number,
    string Language, string[] Finishes, decimal? Regular, decimal? Foil, decimal? Etched,
    string? Front, string? Back, string? LocalName, string? Color = null,
    DateOnly? Released = null, string? TypeLine = null, string? Oracle = null, string? Rarity = null,
    Dictionary<string,string>? Legalities = null, decimal? Eur = null, decimal? EurFoil = null)
{
    public CardQuote Quote(CatalogInfo info, string? finish = null)
    {
        finish ??= Finishes.Length == 1 ? Finishes[0] : null;
        var usd = finish != null && Finishes.Contains(finish) ? finish switch
        {
            "nonfoil" => Regular, "foil" => Foil, "etched" => Etched, _ => null
        } : null;
        return new(this, finish, usd, info);
    }
}

public interface ICardCatalog
{
    CatalogInfo? Info();
    IReadOnlyList<Printing> Search(string text, int offset, int limit);
    IReadOnlyList<CardSet> Sets();
    IReadOnlyList<Printing> InSet(string code);
    Snapshot Enrich(Snapshot snapshot);
}

public interface IExchangeRates
{
    Task<ExchangeRate> Latest(CancellationToken token);
}
