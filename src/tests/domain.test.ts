import { test } from "node:test";
import assert from "node:assert/strict";
import {
  hand,
  simulate,
  validate,
  usdToCad,
  type Card,
} from "../domain/deck.js";
import { categories, defaultIntent, evaluate } from "../domain/brackets.js";
test("14 décembre 2026 • seuils des Game Changers", () => {
  const normal = categories.Interaction,
    fast = categories["Mana rapide permanent"];
  assert.equal(new Set(Object.values(categories).flat()).size, 59);
  assert.equal(
    evaluate([
      "Sol Ring",
      "Biorhythm",
      "Coalition Victory",
      "Consecrated Sphinx",
      "Panoptic Mirror",
    ]).level,
    2,
  );
  assert.equal(evaluate(["Entomb", "Mana Drain", "Displacer Kitten"]).level, 3);
  assert.equal(evaluate(["Mox Amber"]).level, 4);
  assert.equal(evaluate(normal.slice(0, 4)).level, 4);
  assert.equal(evaluate(normal.slice(0, 6)).level, 4);
  assert.equal(evaluate(normal.slice(0, 7)).level, 5);
  assert.equal(evaluate(fast.slice(0, 3)).level, 4);
  assert.equal(evaluate(fast.slice(0, 4)).level, 5);
  assert.equal(
    evaluate(["tergrid, god of fright // Tergrid’s Lantern"]).level,
    3,
  );
});
test("intention et rythme", () => {
  assert.equal(evaluate([], { ...defaultIntent, pace: 1 }).level, 1);
  for (const flag of ["combo", "turns", "denial"])
    assert.equal(
      evaluate([], { ...defaultIntent, [flag]: true }).level,
      flag === "denial" ? 5 : 4,
    );
  assert.equal(evaluate(["Thassa's Oracle", "Tainted Pact"]).clues.length, 1);
});
const island: Card = {
  id: 1,
  name: "Island",
  type: "Basic Land — Island",
  colors: ["U"],
  legal: { modern: "legal", commander: "legal" },
};
const leader: Card = {
  ...island,
  id: 2,
  type: "Legendary Creature",
  name: "Talrand, Sky Summoner",
};
test("singleton, taille et identité", () => {
  assert.deepEqual(
    validate("Commander", Array(99).fill(island), [leader], []),
    { errors: [], warnings: [] },
  );
  assert.equal(
    validate("Commander", [leader, { ...island, colors: ["G"] }], [leader], [])
      .errors.length,
    3,
  );
});
test("réserve comprise dans les limites, bans et inconnues", () => {
  const spell = { ...leader, legal: { modern: "banned" } };
  assert.equal(
    validate(
      "Modern",
      [...Array(56).fill(island), ...Array(4).fill(spell)],
      [],
      [spell],
    ).errors.length,
    2,
  );
  assert.ok(
    validate("Modern", [{ name: "Unknown", id: 4 }], [], []).warnings.length,
  );
});
test("main simulée sans remise contre loi hypergéométrique", () => {
  let seed = 333;
  const p = simulate(
    60,
    24,
    20000,
    () => (seed = (seed * 16807) % 2147483647) / 2147483647,
  )!;
  assert.ok(Math.abs(p - hand(60, 24)!) < 0.012);
  assert.equal(hand(6, 3), null);
  assert.equal(hand(7, 4), 1);
  assert.equal(simulate(7, 0), 0);
});
test("conversion CAD en cents, taux inconnu", () => {
  assert.equal(usdToCad(1.38)({ ...island, usd: 155 }), 214);
  assert.equal(usdToCad(null)(island), null);
});
