import { DatabaseSync } from "node:sqlite";
import { z } from "zod";
import {
  formats,
  availability,
  type State,
  type Card,
  type Copy,
  type Slot,
  type Deck,
} from "../domain/deck.js";
import { key, defaultIntent } from "../domain/brackets.js";
import { lookup, type Entry } from "./scryfall.js";
import starter from "./starter.json" with { type: "json" };

const id = z.number().int().positive();
const name = z.string().trim().min(1).max(250);
const quantity = id.max(5000).default(1);
const small = z.string().trim().max(120).default("");
const cents = z.number().int().min(0).max(1e10).nullable().default(null);
const info = z.object({
  set: small,
  number: small,
  finish: small,
  lang: small,
  condition: small,
  location: small,
  notes: z.string().max(4000).default(""),
  paid: cents,
  value: cents,
});
const row = z.object({ name, quantity, info });
const zone = z.enum(["commander", "main", "side"]);
const intent = z.object({
  pace: id.max(5),
  combo: z.boolean(),
  turns: z.boolean(),
  denial: z.boolean(),
});
const command = z.discriminatedUnion("action", [
  z.object({ action: z.literal("add"), rows: z.array(row).min(1).max(20000) }),
  z.object({ action: z.literal("edit"), id, info }),
  z.object({ action: z.literal("remove"), id }),
  z.object({ action: z.literal("deck"), name, format: z.enum(formats) }),
  z.object({ action: z.literal("intent"), id, intent }),
  z.object({ action: z.literal("deleteDeck"), id }),
  z.object({
    action: z.literal("slots"),
    deck: id,
    rows: z.array(z.object({ name, quantity, zone })).min(1).max(1000),
  }),
  z.object({ action: z.literal("drop"), id }),
  z.object({ action: z.literal("link"), id, copy: id.nullable() }),
  z.object({ action: z.literal("fill"), deck: id }),
  z.object({
    action: z.literal("rate"),
    rate: z.number().positive().max(100).nullable(),
  }),
]);
export class Store {
  db: DatabaseSync;
  constructor(file: string) {
    this.db = new DatabaseSync(file);
    this.db.exec(`
 PRAGMA foreign_keys=ON;
 PRAGMA busy_timeout=3000;
 CREATE TABLE IF NOT EXISTS cards(id INTEGER PRIMARY KEY, k TEXT UNIQUE, details TEXT NOT NULL);
 CREATE TABLE IF NOT EXISTS copies(id INTEGER PRIMARY KEY AUTOINCREMENT,card INTEGER NOT NULL REFERENCES cards,info TEXT NOT NULL,UNIQUE(id,card));
 CREATE TABLE IF NOT EXISTS decks(id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT,format TEXT,intent TEXT);
 CREATE TABLE IF NOT EXISTS slots(id INTEGER PRIMARY KEY AUTOINCREMENT,deck INTEGER NOT NULL REFERENCES decks ON DELETE CASCADE,card INTEGER NOT NULL REFERENCES cards,zone TEXT NOT NULL,copy INTEGER UNIQUE, FOREIGN KEY(copy,card) REFERENCES copies(id,card));
 CREATE TABLE IF NOT EXISTS cache(query TEXT PRIMARY KEY, stamp INTEGER, names TEXT);
 CREATE TABLE IF NOT EXISTS prices(card INTEGER REFERENCES cards,stamp TEXT,cents INTEGER,currency TEXT,source TEXT);
 CREATE TABLE IF NOT EXISTS settings(id INTEGER PRIMARY KEY,rate REAL);
 `);
    if (!this.db.prepare("SELECT 1 FROM cards LIMIT 1").get())
      this.atomic(() => starter.forEach((c) => this.catalog(c)));
  }
  atomic<T>(fn: () => T): T {
    this.db.exec("BEGIN IMMEDIATE");
    try {
      const result = fn();
      this.db.exec("COMMIT");
      return result;
    } catch (error) {
      this.db.exec("ROLLBACK");
      throw error;
    }
  }
  private catalog(c: Entry) {
    const id = this.card(c.name);
    this.db
      .prepare("UPDATE cards SET details=? WHERE id=?")
      .run(JSON.stringify(c), id);
    if (c.usd != null)
      this.db
        .prepare("INSERT INTO prices VALUES(?,?,?,?,?)")
        .run(id, c.updated!, c.usd, "USD", "Scryfall");
  }
  private card(name: string) {
    const k = key(name);
    const current = this.db.prepare("SELECT id FROM cards WHERE k=?").get(k);
    return current
      ? Number(current.id)
      : Number(
          this.db
            .prepare("INSERT INTO cards(k,details) VALUES(?,?)")
            .run(k, JSON.stringify({ name })).lastInsertRowid,
        );
  }
  async search(query: string, fetcher = lookup) {
    const q = name.parse(query);
    const cached = this.db.prepare("SELECT * FROM cache WHERE query=?").get(q);
    if (cached && Number(cached.stamp) > Date.now() - 86400000)
      return JSON.parse(String(cached.names)) as string[];
    const cards = await fetcher(q);
    const names = cards.map((c) => c.name);
    this.atomic(() => {
      cards.forEach((c) => this.catalog(c));
      this.db
        .prepare("INSERT OR REPLACE INTO cache VALUES(?,?,?)")
        .run(q, Date.now(), JSON.stringify(names));
    });
    return names;
  }
  history(id: number) {
    return this.db
      .prepare("SELECT * FROM prices WHERE card=? ORDER BY rowid DESC LIMIT 25")
      .all(id);
  }
  state(): State {
    const rows = (table: string) =>
      this.db.prepare("SELECT * FROM " + table + " ORDER BY id").all();
    return {
      cards: rows("cards").map((r) => ({
        ...JSON.parse(String(r.details)),
        id: r.id,
      })) as Card[],
      copies: rows("copies").map((r) => ({
        ...JSON.parse(String(r.info)),
        id: r.id,
        card: r.card,
      })) as Copy[],
      decks: rows("decks").map((r) => ({
        ...r,
        intent: JSON.parse(String(r.intent)),
      })) as Deck[],
      slots: rows("slots") as unknown as Slot[],
      rate:
        (this.db.prepare("SELECT rate FROM settings WHERE id=1").get()
          ?.rate as number) ?? null,
    };
  }
  mutate(value: unknown) {
    const cmd = command.parse(value);
    const db = this.db;
    function quote(card: number, cents: number | null, copy: number) {
      if (cents != null)
        db.prepare("INSERT INTO prices VALUES(?,?,?,?,?)").run(
          card,
          new Date().toISOString(),
          cents,
          "CAD",
          "Exemplaire #" + copy,
        );
    }
    this.atomic(() => {
      switch (cmd.action) {
        case "add": {
          if (cmd.rows.reduce((s, r) => s + r.quantity, 0) > 20000)
            throw Error("Maximum de 20 000 exemplaires par import.");
          const add = db.prepare("INSERT INTO copies(card,info) VALUES(?,?)");
          for (const r of cmd.rows) {
            const card = this.card(r.name);
            for (let n = 0; n < r.quantity; n++) {
              const copy = add.run(card, JSON.stringify(r.info));
              quote(card, r.info.value, Number(copy.lastInsertRowid));
            }
          }
          break;
        }
        case "edit": {
          const old = db.prepare("SELECT * FROM copies WHERE id=?").get(cmd.id);
          if (!old) throw Error("Exemplaire introuvable.");
          db.prepare("UPDATE copies SET info=? WHERE id=?").run(
            JSON.stringify(cmd.info),
            cmd.id,
          );
          if (JSON.parse(String(old.info)).value !== cmd.info.value)
            quote(Number(old.card), cmd.info.value, cmd.id);
          break;
        }
        case "remove":
          db.prepare("UPDATE slots SET copy=NULL WHERE copy=?").run(cmd.id);
          db.prepare("DELETE FROM copies WHERE id=?").run(cmd.id);
          break;
        case "deck":
          db.prepare("INSERT INTO decks(name,format,intent) VALUES(?,?,?)").run(
            cmd.name,
            cmd.format,
            JSON.stringify(defaultIntent),
          );
          break;
        case "deleteDeck":
          db.prepare("DELETE FROM decks WHERE id=?").run(cmd.id);
          break;
        case "intent":
          db.prepare("UPDATE decks SET intent=? WHERE id=?").run(
            JSON.stringify(cmd.intent),
            cmd.id,
          );
          break;
        case "slots": {
          if (cmd.rows.reduce((s, r) => s + r.quantity, 0) > 1000)
            throw Error("Maximum de 1 000 cartes à la fois.");
          const insert = db.prepare(
            "INSERT INTO slots(deck,card,zone) VALUES(?,?,?)",
          );
          for (const row of cmd.rows) {
            const card = this.card(row.name);
            for (let i = 0; i < row.quantity; i++)
              insert.run(cmd.deck, card, row.zone);
          }
          break;
        }
        case "link":
          if (
            cmd.copy !== null &&
            db
              .prepare("SELECT id FROM slots WHERE copy=? AND id<>?")
              .get(cmd.copy, cmd.id)
          )
            throw Error("Exemplaire déjà réservé.");
          if (
            cmd.copy !== null &&
            !db
              .prepare(
                "SELECT 1 FROM slots s JOIN copies c ON c.card=s.card WHERE s.id=? AND c.id=?",
              )
              .get(cmd.id, cmd.copy)
          )
            throw Error("Exemplaire incompatible.");
          db.prepare("UPDATE slots SET copy=? WHERE id=?").run(
            cmd.copy,
            cmd.id,
          );
          break;
        case "drop":
          db.prepare("DELETE FROM slots WHERE id=?").run(cmd.id);
          break;
        case "fill": {
          const link = db.prepare("UPDATE slots SET copy=? WHERE id=?");
          for (const g of availability(this.state(), cmd.deck).groups) {
            const open = g.slots.filter((s) => !s.copy);
            g.free
              .slice(0, open.length)
              .forEach((copy, i) => link.run(copy.id, open[i].id));
          }
          break;
        }
        case "rate":
          db.prepare("INSERT OR REPLACE INTO settings VALUES(1,?)").run(
            cmd.rate,
          );
      }
    });
    return this.state();
  }
}
