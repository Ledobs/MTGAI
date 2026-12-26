import type { Card } from "../domain/deck.js";
import { setTimeout as pause } from "node:timers/promises";
const headers = {
  "User-Agent": "DeckLabLocal/0.1 (personal collection manager)",
  Accept: "application/json",
  "Content-Type": "application/json",
};
let next = 0,
  busy = false;
export type Entry = Omit<Card, "id">;
type Raw = {
  name: string;
  type_line: string;
  mana_cost?: string;
  oracle_text?: string;
  card_faces?: Raw[];
  cmc: number;
  color_identity: string[];
  produced_mana?: string[];
  prices: { usd: string | null };
  set: string;
  collector_number: string;
  oracle_id: string;
  legalities: Record<string, string>;
};
function transform(r: Raw): Entry {
  return {
    name: r.name,
    oracle: r.oracle_id,
    type: r.type_line,
    text:
      r.oracle_text ??
      r.card_faces?.map((f) => f.oracle_text).join("\n//\n") ??
      "",
    cost: r.mana_cost ?? r.card_faces?.[0].mana_cost,
    mv: r.cmc,
    colors: r.color_identity,
    sources: r.produced_mana,
    usd: r.prices.usd == null ? null : Math.round(Number(r.prices.usd) * 100),
    updated: new Date().toISOString(),
    set: r.set.toUpperCase(),
    number: r.collector_number,
    legal: r.legalities,
  };
}
async function request(path: string, body?: string): Promise<Entry[]> {
  if (busy || next - Date.now() > 1000)
    throw Error("Scryfall en pause. Réessayer dans un instant.");
  busy = true;
  try {
    if (next > Date.now()) await pause(next - Date.now());
    next = Date.now() + 650;
    const r = await fetch("https://api.scryfall.com/cards/" + path, {
      method: body ? "POST" : "GET",
      body,
      headers,
      signal: AbortSignal.timeout(12000),
    });
    if (r.status === 429) {
      next =
        Date.now() +
        Math.max(30, Number(r.headers.get("retry-after")) || 30) * 1000;
      throw Error("Limite Scryfall atteinte. Attendre au moins 30 secondes.");
    }
    if (r.status === 404) return [];
    if (!r.ok)
      throw Error(
        "Recherche Scryfall impossible (" +
          r.status +
          "). Vérifier la syntaxe.",
      );
    const data = (await r.json()) as { data: Raw[] };
    return data.data.map(transform);
  } catch (err) {
    if (err instanceof TypeError || err instanceof DOMException)
      throw Error(
        "Scryfall inaccessible. Le catalogue local reste disponible.",
      );
    throw err;
  } finally {
    busy = false;
  }
}
export function lookup(query: string) {
  return request(
    "search?q=" +
      encodeURIComponent("(" + query + ") lang:en") +
      "&unique=cards",
  );
}
export async function starter(names: string[]) {
  const rows = await request(
    "collection",
    JSON.stringify({ identifiers: names.map((name) => ({ name })) }),
  );
  if (rows.length !== names.length)
    throw Error(
      "Cartes manquantes " +
        names.filter((n) => !rows.some((r) => r.name === n)),
    );
  return rows;
}
