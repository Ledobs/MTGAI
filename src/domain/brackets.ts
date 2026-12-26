// Liste publiée par le Commander Format Panel. Voir la source ci-dessous.
export const bracketSource =
  "https://magic.wizards.com/en/news/announcements/commander-brackets-beta-update-december-14-2026";
export const categories = {
  Interaction: [
    "Aura Shards",
    "Braids, Cabal Minion",
    "Cyclonic Rift",
    "Drannith Magistrate",
    "Farewell",
    "Fierce Guardianship",
    "Force of Will",
    "Glacial Chasm",
    "Grand Arbiter Augustin IV",
    "Humility",
    "Narset, Parter of Veils",
    "Notion Thief",
    "Opposition Agent",
    "Orcish Bowmasters",
    "Teferi's Protection",
    "Tergrid, God of Fright",
    "The Tabernacle at Pendrell Vale",
  ],
  Tuteurs: [
    "Crop Rotation",
    "Demonic Consultation",
    "Demonic Tutor",
    "Enlightened Tutor",
    "Entomb",
    "Gamble",
    "Gifts Ungiven",
    "Imperial Seal",
    "Intuition",
    "Mystical Tutor",
    "Natural Order",
    "Survival of the Fittest",
    "Tainted Pact",
    "Vampiric Tutor",
    "Worldly Tutor",
  ],
  Ressources: [
    "Bolas's Citadel",
    "Field of the Dead",
    "Griselbrand",
    "Jeska's Will",
    "Mana Drain",
    "Necropotence",
    "Rhystic Study",
    "Seedborn Muse",
    "Smothering Tithe",
    "Sylvan Primordial",
    "The One Ring",
  ],
  "Mana rapide permanent": [
    "Ancient Tomb",
    "Chrome Mox",
    "Gaea's Cradle",
    "Gemstone Caverns",
    "Grim Monolith",
    "Lion's Eye Diamond",
    "Mana Vault",
    "Mishra's Workshop",
    "Mox Amber",
    "Mox Diamond",
    "Mox Opal",
    "Serra's Sanctum",
  ],
  Combos: [
    "Ad Nauseam",
    "Displacer Kitten",
    "Thassa's Oracle",
    "Underworld Breach",
  ],
};
export const levels = [
  "Exhibition",
  "Battlecruiser",
  "Clash",
  "High-Power",
  "Unlimited",
];
export const plans = [
  "Thématique • ~9 tours",
  "Progressif • ~8 tours",
  "Soutenu • ~7 tours",
  "Explosif • ~5 tours",
  "Puissance maximale",
];
export type Intent = {
  pace: number;
  combo: boolean;
  turns: boolean;
  denial: boolean;
};
export const defaultIntent: Intent = {
  pace: 2,
  combo: false,
  turns: false,
  denial: false,
};
export const key = (s: string) =>
  s.trim().replace(/[’‘]/g, "'").replace(/\s+/g, " ").toLowerCase();
const front = (s: string) => key(s).split(/\s*\/\/\s*/)[0];
const byName = new Map(
  Object.entries(categories).flatMap(([group, names]) =>
    names.map((n) => [front(n), group] as const),
  ),
);
export function evaluate(names: string[], intent = defaultIntent) {
  const hits = names.flatMap((name) => {
    const group = byName.get(front(name));
    return group ? [{ name, group }] : [];
  });
  const fast = hits.filter((h) => h.group === "Mana rapide permanent").length;
  const reasons: string[] = [];
  let level = intent.pace;
  function requireLevel(min: number, reason: string) {
    level = Math.max(level, min);
    reasons.push(reason + " → B" + min + " minimum");
  }
  if (hits.length)
    requireLevel(
      hits.length > 6 ? 5 : hits.length > 3 ? 4 : 3,
      hits.length + " Game Changer(s)",
    );
  if (fast) requireLevel(fast > 3 ? 5 : 4, fast + " de mana rapide permanent");
  if (intent.combo) requireLevel(4, "Combo intentionnelle à deux cartes");
  if (intent.turns) requireLevel(4, "Plusieurs tours supplémentaires prévus");
  if (intent.denial) requireLevel(5, "Privation massive de terrains");
  const keys = new Set(names.map(front));
  const clues: string[] = [];
  if (
    keys.has("thassa's oracle") &&
    (keys.has("demonic consultation") || keys.has("tainted pact"))
  )
    clues.push("Combo possible avec Thassa’s Oracle");
  if (
    ["armageddon", "ravages of war", "winter orb", "obliterate", "stasis"].some(
      (n) => keys.has(n),
    )
  )
    clues.push("Privation de terrains possible");
  return { hits, fast, level, reasons, clues };
}
