import Papa from "papaparse";
import type { CopyInfo, Slot } from "./deck.js";
import { key } from "./brackets.js";
export type Batch = { name: string; quantity: number; info: CopyInfo };
export function money(raw: string) {
  const value = raw
    .trim()
    .replace(/\s|\$|CAD/gi, "")
    .replace(",", ".");
  if (!value) return null;
  if (!/^\d+(\.\d{1,2})?$/.test(value))
    throw Error("Montant CAD invalide • " + raw);
  return Math.round(Number(value) * 100);
}
export function parseCsv(text: string): Batch[] {
  const data = Papa.parse<Record<string, string>>(text.trim(), {
    header: true,
    skipEmptyLines: "greedy",
    delimitersToGuess: [",", ";", "\t"],
    transformHeader: (s) => key(s).replace(/^\uFEFF/, ""),
  });
  const error = data.errors.find((e) => e.code !== "UndetectableDelimiter");
  if (error)
    throw Error(
      "CSV invalide vers la ligne " +
        ((error.row ?? 0) + 2) +
        " • " +
        error.code,
    );
  if (!data.data.length) throw Error("Fichier vide ou sans en-tête.");
  return data.data.map((r, i) => {
    function get(...fields: string[]) {
      return fields.map((f) => r[f]?.trim()).find(Boolean) || "";
    }
    const name = get("name", "card name", "card", "nom", "name (english)");
    const quantity = Number(
      get("quantity", "qty", "count", "quantité", "amount", "quantity owned") ||
        1,
    );
    if (
      !name ||
      !Number.isInteger(quantity) ||
      quantity <= 0 ||
      quantity > 5000
    )
      throw Error("Ligne " + (i + 2) + " • nom ou quantité invalide.");
    const finish = get("finish", "foil", "printing", "finition", "foiling");
    const cad =
      get(
        "purchase price currency",
        "currency",
        "price currency",
      ).toUpperCase() === "CAD";
    const paid =
      get("paid cad", "purchase price cad", "achat cad") ||
      (cad ? get("purchase price", "purchase price (per item)", "price") : "");
    return {
      name,
      quantity,
      info: {
        set: get(
          "set code",
          "edition code",
          "edition",
          "set",
          "set name",
          "édition",
        ).toUpperCase(),
        number: get(
          "collector number",
          "collector #",
          "card number",
          "number",
          "numéro",
          "collector_number",
        ),
        finish: /^(1|yes|true|foil|oui|f)$/i.test(finish)
          ? "Foil"
          : /^(0|no|false|nonfoil|non-foil|normal|regular|non|)$/i.test(finish)
            ? "Normale"
            : finish,
        lang: get("language", "lang", "langue") || "EN",
        condition: get("condition", "card condition", "état") || "NM",
        location: get("location", "binder name", "binder", "emplacement"),
        notes: get("notes", "comment", "comments"),
        paid: money(paid),
        value: money(get("value cad", "valeur cad")),
      },
    };
  });
}
export const profiles = [
  "Deck Lab",
  "Moxfield",
  "ManaBox",
  "Archidekt",
  "Deckbox",
];
export function exportCsv(rows: Batch[], profile: string) {
  const amount = (n: number | null) => (n === null ? "" : (n / 100).toFixed(2));
  const dataset = rows.map(({ name, quantity, info: c }) => {
    const foil = c.finish === "Foil";
    switch (profile) {
      case "Moxfield":
        return {
          Count: quantity,
          Name: name,
          Edition: c.set,
          "Collector Number": c.number,
          Foil: foil ? "foil" : c.finish === "Normale" ? "" : c.finish,
          Condition: c.condition,
          Language: c.lang,
        };
      case "ManaBox":
        return {
          Name: name,
          "Set code": c.set,
          "Collector number": c.number,
          Foil: foil ? "foil" : c.finish === "Normale" ? "normal" : c.finish,
          Quantity: quantity,
          Condition: c.condition,
          Language: c.lang,
          "Purchase price": amount(c.paid),
          "Purchase price currency": "CAD",
          "Binder Name": c.location,
        };
      case "Archidekt":
        return {
          Quantity: quantity,
          "Card Name": name,
          "Set Code": c.set,
          "Collector Number": c.number,
          Printing: c.finish === "Normale" ? "Normal" : c.finish,
          Condition: c.condition,
          Language: c.lang,
        };
      case "Deckbox":
        return {
          Count: quantity,
          Name: name,
          Edition: c.set,
          "Card Number": c.number,
          Foil: foil ? "foil" : "",
          Condition: c.condition,
          Language: c.lang,
        };
      default:
        return {
          Name: name,
          Quantity: quantity,
          "Set code": c.set,
          "Collector number": c.number,
          Finish: c.finish,
          Language: c.lang,
          Condition: c.condition,
          Location: c.location,
          Notes: c.notes,
          "Paid CAD": amount(c.paid),
          "Value CAD": amount(c.value),
        };
    }
  });
  return "\uFEFF" + Papa.unparse(dataset, { escapeFormulae: true });
}
export function parseList(text: string, start: Slot["zone"] = "main") {
  let zone = start;
  const rows = [];
  for (const line of text.split(/\r?\n/)) {
    const raw = line.trim();
    if (!raw || raw.startsWith("//")) continue;
    if (
      /^(commander|commandant|deck|mainboard|sideboard|réserve):?$/i.test(raw)
    ) {
      zone = /^comm/i.test(raw)
        ? "commander"
        : /^(side|ré)/i.test(raw)
          ? "side"
          : "main";
      continue;
    }
    const m = raw.match(
      /^(?:(\d+)x?\s+)?(.+?)(?:\s+\([\w-]+\)\s+\S+)?(?:\s+\*F\*)?$/,
    );
    if (!m) throw Error("Ligne invalide • " + raw);
    rows.push({ name: m[2], quantity: Number(m[1] || 1), zone });
  }
  if (!rows.length) throw Error("Ajouter au moins une carte.");
  return rows;
}
