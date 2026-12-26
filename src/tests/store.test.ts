import { test } from "node:test";
import assert from "node:assert/strict";
import { Store } from "../data/store.js";
import { availability } from "../domain/deck.js";
import { parseCsv, exportCsv, profiles, parseList } from "../domain/imports.js";
test("formats CSV et décimales québécoises", () => {
  const rows = parseCsv(
    'Name;Quantity;Value CAD;Collector number;Foil;Notes\n"Talrand, Sky Summoner";2;4,33;005;yes;"a;b"',
  );
  assert.equal(rows[0].info.value, 433);
  for (const p of profiles) {
    const r = parseCsv(exportCsv(rows, p))[0];
    assert.equal(r.info.finish, "Foil");
    assert.equal(r.info.number, "005");
    assert.equal(r.name, rows[0].name);
  }
  assert.deepEqual(parseCsv(exportCsv(rows, profiles[0])), rows);
  assert.throws(() => parseCsv("Count,Name\n-1,Opt"));
  assert.equal(
    parseCsv(
      "Quantity,Name,Purchase Price,Purchase Price Currency\n1,Opt,3.99,USD",
    )[0].info.paid,
    null,
  );
});
test("liste Arena et zones", () => {
  assert.deepEqual(
    parseList(
      "Commander\n1 Talrand, Sky Summoner (M13) 72\nDeck\n20x Island",
    )[0],
    { name: "Talrand, Sky Summoner", quantity: 1, zone: "commander" },
  );
});
test("construction libre, réservations, conflit, suppression sans perte du deck", () => {
  const s = new Store(":memory:");
  for (const name of ["A", "B"])
    s.mutate({ action: "deck", name, format: "Commander" });
  for (const deck of [1, 2])
    s.mutate({ action: "slots", deck, rows: parseList("1 Counterspell") });
  assert.equal(availability(s.state(), 1).available, 0);
  s.mutate({
    action: "add",
    rows: parseCsv("Count,Name\n1,counterspell\n1,Forest"),
  });
  assert.throws(
    () => s.mutate({ action: "link", id: 2, copy: 2 }),
    /incompatible/,
  );
  s.mutate({ action: "fill", deck: 1 });
  const b = availability(s.state(), 2);
  assert.equal(b.owned, 1);
  assert.equal(b.available, 0);
  assert.throws(() => s.mutate({ action: "link", id: 2, copy: 1 }), /réservé/);
  s.mutate({ action: "deleteDeck", id: 1 });
  assert.equal(availability(s.state(), 2).available, 1);
  s.mutate({ action: "fill", deck: 2 });
  assert.equal(s.mutate({ action: "remove", id: 1 }).slots[0].copy, null);
  s.db.close();
});
test("cache et enrichissement des cartes saisies hors ligne", async () => {
  const s = new Store(":memory:");
  s.mutate({ action: "add", rows: parseCsv("Name,Count\nMy Card,3") });
  let n = 0;
  const fetcher = async () => {
    n++;
    return [{ name: "My Card", type: "Land" }];
  };
  for (let i = 0; i < 2; i++) await s.search("my", fetcher);
  assert.equal(n, 1);
  assert.equal(
    s.state().cards.find((c) => c.id === s.state().copies[0].card)?.type,
    "Land",
  );
  s.db.close();
});
