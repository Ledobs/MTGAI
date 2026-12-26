// Mini-catalogue pour démarrer à froid sans réseau. Actualiser manuellement seulement.
import { writeFileSync } from "node:fs";
import { starter } from "../dist/data/scryfall.js";
const names =
  "Plains|Island|Swamp|Mountain|Forest|Sol Ring|Arcane Signet|Command Tower|Lightning Bolt|Counterspell|Swords to Plowshares|Llanowar Elves|Dark Ritual|Rhystic Study|Smothering Tithe|Cyclonic Rift|Demonic Tutor|Mana Drain|Ancient Tomb|Mox Amber|Thassa's Oracle|Tainted Pact|Demonic Consultation|Armageddon|Time Warp|Cultivate|Farseek|Kodama's Reach|Nature's Lore|Birds of Paradise|Path to Exile|Evolving Wilds|Exotic Orchard|Reliquary Tower|Swiftfoot Boots|Lightning Greaves|Solemn Simulacrum|Brainstorm|Opt|Ponder|Negate|Consider|Talrand, Sky Summoner|Atraxa, Praetors' Voice|The Ur-Dragon|Krenko, Mob Boss|Giada, Font of Hope|Lathril, Blade of the Elves|Muldrotha, the Gravetide|Yuriko, the Tiger's Shadow|Edgar Markov|Aesi, Tyrant of Gyre Strait|The One Ring|Wrath of God|Toxic Deluge|Landslide|Entomb|Griselbrand|Sylvan Primordial|Mox Opal|Mana Crypt|Black Lotus|Displacer Kitten|Vampiric Tutor|Fellwar Stone|Beast Within|Rampant Growth|Elvish Mystic|Heroic Intervention|Windfall|Murder|Giant Growth".split(
    "|",
  );
const cards = await starter(names);
writeFileSync("src/data/starter.json", JSON.stringify(cards, null, 2) + "\n");
console.log(cards.length, "cartes");
