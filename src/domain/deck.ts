import type { Intent } from "./brackets.js";
export const formats = [
  "Commander",
  "Modern",
  "Pioneer",
  "Standard",
  "Legacy",
  "Pauper",
  "Vintage",
  "Libre",
] as const;
export type Format = (typeof formats)[number];
export type Card = {
  name: string;
  id: number;
  oracle?: string;
  type?: string;
  text?: string;
  cost?: string;
  mv?: number;
  colors?: string[];
  sources?: string[];
  legal?: Record<string, string>;
  usd?: number | null;
  updated?: string;
  set?: string;
  number?: string;
};
export type CopyInfo = {
  set: string;
  number: string;
  finish: string;
  lang: string;
  condition: string;
  location: string;
  notes: string;
  paid: number | null;
  value: number | null;
};
export type Copy = CopyInfo & { id: number; card: number };
export type Slot = {
  id: number;
  deck: number;
  card: number;
  copy: number | null;
  zone: "main" | "side" | "commander";
};
export type Deck = { id: number; name: string; format: Format; intent: Intent };
export type State = {
  cards: Card[];
  copies: Copy[];
  decks: Deck[];
  slots: Slot[];
  rate: number | null;
};
export type PriceAdapter = (card: Card) => number | null;
export function usdToCad(rate: number | null): PriceAdapter {
  return (c) => (rate && c.usd != null ? Math.round(c.usd * rate) : null);
}
export function prices(state: State): PriceAdapter {
  const quotes = new Map<number, number>();
  for (const copy of state.copies)
    if (copy.value != null) quotes.set(copy.card, copy.value);
  const convert = usdToCad(state.rate);
  return (card) => quotes.get(card.id) ?? convert(card);
}
// Une copie déjà réservée à un autre deck n'est jamais réaffectée implicitement.
export function availability(state: State, deck: number) {
  const own = state.slots.filter((s) => s.deck === deck);
  const reserved = new Map(
    state.slots.filter((s) => s.copy !== null).map((s) => [s.copy, s.deck]),
  );
  const inventory = new Map<number, Copy[]>();
  for (const c of state.copies) {
    const list = inventory.get(c.card) ?? [];
    list.push(c);
    inventory.set(c.card, list);
  }
  const needed = new Map<number, number>();
  const groups = Array.from(new Set(own.map((s) => s.card))).map((id) => {
    const stock = inventory.get(id) ?? [];
    const slots = own.filter((s) => s.card === id);
    const assigned = slots.filter((s) => s.copy !== null).length;
    const free = stock.filter((c) => !reserved.has(c.id));
    const blocked = stock.filter(
      (c) => reserved.has(c.id) && reserved.get(c.id) !== deck,
    );
    const missing = Math.max(0, slots.length - assigned - free.length);
    if (missing) needed.set(id, missing);
    return {
      id,
      stock,
      slots,
      assigned,
      free,
      blocked,
      missing,
      absent: Math.max(0, slots.length - stock.length),
    };
  });
  const count = (field: "absent" | "missing" | "assigned") =>
    groups.reduce((sum, g) => sum + g[field], 0);
  return {
    groups,
    needed,
    total: own.length,
    owned: own.length - count("absent"),
    available: own.length - count("missing"),
    assigned: count("assigned"),
  };
}
export const land = (c: Card) =>
  /\bLand\b/.test(c.type?.split(" // ")[0] ?? "");
export function validate(
  format: Format,
  main: Card[],
  command: Card[],
  side: Card[],
  now = Date.now(),
) {
  const errors: string[] = [],
    warnings: string[] = [];
  if (format === "Libre") return { errors, warnings };
  const cmd = format === "Commander";
  if (cmd) {
    if (command.length !== 1)
      errors.push("Choisir un commandant unique (partenaires hors périmètre).");
    if (main.length + command.length !== 100)
      errors.push("100 cartes requises, commandant compris.");
    if (side.length) errors.push("Réserve non prise en charge en Commander.");
    const leader = command[0];
    if (
      leader?.type &&
      !/Legendary .*Creature/.test(leader.type) &&
      !leader.text?.includes("can be your commander")
    ) {
      if (/Legendary .*Artifact/.test(leader.type))
        warnings.push(
          "Vérifier l’admissibilité de cet artefact comme commandant.",
        );
      else
        errors.push(
          leader.name + " ne semble pas admissible comme commandant.",
        );
    }
    if (!leader?.colors) warnings.push("Identité du commandant à vérifier.");
  } else {
    if (main.length < 60)
      errors.push("Au moins 60 cartes dans le deck principal.");
    if (side.length > 15) errors.push("Maximum de 15 cartes en réserve.");
    if (command.length) errors.push("Ce format ne prévoit pas de commandant.");
  }
  const all = [...main, ...command, ...side];
  let unknown = 0,
    stale = 0;
  for (const cards of Object.values(
    Object.groupBy(all, (c) => c.oracle || c.name),
  )) {
    if (!cards) continue;
    const c = cards[0],
      status = c.legal?.[format.toLowerCase()];
    if (!status || !c.type || (cmd && !c.colors)) unknown++;
    if (c.updated && now - Date.parse(c.updated) > 7 * 86400000) stale++;
    if (status === "banned" || status === "not_legal")
      errors.push(
        c.name + (status === "banned" ? " est bannie." : " est hors format."),
      );
    if (
      cmd &&
      command[0]?.colors &&
      c.colors?.some((color) => !command[0].colors!.includes(color))
    )
      errors.push(c.name + " est hors identité couleur.");
    const basic =
      /Basic .*Land/.test(c.type ?? "") ||
      /^(snow-covered )?(island|forest|swamp|mountain|plains|wastes)$/i.test(
        c.name,
      );
    const n = c.text?.match(/deck can have up to (\w+) cards named/i)?.[1];
    const limit = n
      ? [
          "zero",
          "one",
          "two",
          "three",
          "four",
          "five",
          "six",
          "seven",
          "eight",
          "nine",
          "ten",
        ].indexOf(n)
      : status === "restricted" || cmd
        ? 1
        : 4;
    if (limit < 0) warnings.push("Limite spéciale à vérifier pour " + c.name);
    else if (
      cards.length > limit &&
      !basic &&
      !c.text?.includes("any number of cards named")
    )
      errors.push(c.name + " dépasse la limite de " + limit + ".");
  }
  if (unknown)
    warnings.push(
      unknown +
        " nom(s) avec données incomplètes. Chercher sur Scryfall pour vérifier la légalité.",
    );
  if (stale)
    warnings.push(
      stale + " fiche(s) de plus de 7 jours. Vérifier les bannissements.",
    );
  return { errors, warnings };
}
// Probabilité sans remise, paramètres restreints aux tailles de mains usuelles.
export function hand(size: number, lands: number, draw = 7, min = 2, max = 4) {
  if (size < draw || lands < 0 || lands > size || draw < 0) return null;
  function choose(n: number, k: number) {
    if (k < 0 || k > n) return 0;
    let v = 1;
    for (let i = 1; i <= k; i++) v = (v * (n - i + 1)) / i;
    return v;
  }
  let good = 0;
  for (let i = min; i <= max; i++)
    good += choose(lands, i) * choose(size - lands, draw - i);
  return good / choose(size, draw);
}
export function simulate(
  size: number,
  lands: number,
  trials = 5000,
  random = Math.random,
) {
  if (size < 7 || lands < 0 || lands > size || trials < 1) return null;
  let good = 0;
  for (let i = 0; i < trials; i++) {
    let drawn = 0;
    for (let j = 0; j < 7; j++)
      if (random() < (lands - drawn) / (size - j)) drawn++;
    if (drawn >= 2 && drawn <= 4) good++;
  }
  return good / trials;
}
