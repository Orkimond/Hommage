# Campaign plan

Implementation plan for the 24-game campaign in the Claude Doc "Hommage campaign"
(https://claude.ai/artifact/QedRAi4RRofmze7mXdTyeu: the main tab, "Set choices" and "Starting positions"), read on 1 Jan 2027.
The doc says everything goes in as written and changes after a full playthrough, so this plan builds it as written.
Where the doc leaves a number open, the plan suggests a first value; the user decides.

Nothing is built yet.

## 1. Review of the campaign doc

### What checks out

- Every mercenary, item, battlefield, daily event, hero, unit and building the doc names exists in the game.
- Item offers match the calendar. Item rounds 4, 8, 12, 16 and 20 offer tier 1 to 5 items, and the merchant never sells above the next item round's tier.
- No side is offered an item its faction can never get. The one exception is Sun Banner for the Elves in Elves 2, which the doc marks as a map rule.
- Every daily event appears only from the round it becomes available, and no game repeats a battlefield.
- Heroes: every hero is an enemy once. Gwendalyn, Smaug, Bob and the Grafter are enemies twice, as the doc says, and you never face your own hero.
- Head starts use today's prices. For example, Orcs 1's 24 gold includes the Mercenary Guild at 15.
- Corpse storage works for Undead 3. The Graveyard and Bone Masonry hold 30 each (60 together), which covers Honed Scythes at 60.
- Leech, Steal, Fast (as on the Catapult), Shield placement and Taunt work as the doc describes. Taunt pulls only Ranged and Flying attackers, as it says.
- The Grafter's parts don't repeat the keywords Abominations already have or gain from him.

### Problems and gaps

| # | Map | Problem | Suggestion |
|---|---|---|---|
| R1 | Elves 1 | The doc says Smaug's Dragon "grows every round". Under his hero rule it grows only when he buys another Dragon, and his tier 5 pool refills every 6 rounds. As written, it grows about twice a game. | **Decided (user, 1 Jan):** see D1 below. |
| R2 | Humans 3 | The main tab says you "maybe" start with the Recruiting Hall and Money Lender. The Starting positions tab leaves them out. | **Decided (user, 1 Jan):** see D2 below. |
| R3 | Undead 1 | Choosing Dracula's place in the deck before every fight adds a screen to every round. | **Decided (user, 1 Jan):** see D3 below. |
| R4 | Elves 3 | "The horde never runs out" and "dawn" need exact rules. What comes back, when, and how does a fight score? | Each enemy unit that dies goes to the bottom of their deck. The fight ends after N turns. You win it if any of your units is standing, and they win if you are wiped out first. |
| R5 | Dungeon 2 | The game has no table limit today, so "three cards" is a new fight rule. It has to say what counts toward the three. | Summons and Shield units count. A retreat frees a place. A Gate or summon that finds no room is lost. |
| R6 | Inferno 1–3, Fortress 3, Dungeon 3 | The engine has one army per side. These maps need merged enemy armies, two fronts, a maze of three groups and two cities. | This is the biggest piece of work, so it comes last (phase 5). Fortress 3 and Dungeon 3 come in phase 4 on simpler terms. |
| R7 | Orcs 1 | Both clans hire from one Guild row, but the Guild now has levels and per-slot prices (changed on 1 Jan). | You choose first and the rival takes from what's left. Each clan's own level decides which slots it may buy from. |
| R8 | Many | Several enemy plans need AI behaviours the AI doesn't have yet (list in section 4). | Add them as switches on the existing doctrine, or use scripted steps like the current tutorial opponents. |
| R9 | All special maps | The AI's learned values assume normal rules. The Hard network would misjudge a wall, eggs or a 3-card table. | Enemies on special maps use the Expert, which plays its plans out with real fights under the map's rules, plus the map's doctrine. |
| R10 | Several | Altered units need "a new name and a new look", and new pieces need art: the wall, gravestones, eggs, Dracula, the Golem. The current art is private placeholder art. | Decide where the art comes from. Until then, use tinted versions of the nearest unit. |

### Decided

The user's decisions (1 Jan 2027, in chat). These replace what the campaign doc says where they differ.

- **D1. Elves 1, dragon hunt:**
  - The enemy AI's top priority is buying more Dragons. For Smaug, each one grows the Dragon he has.
  - The enemy's Dragon pool (tier 5) grows twice as fast as in a normal game: every 3 rounds instead of 6.
  - There is no other growth rule.
- **D2. Humans 3, border raid:**
  - **Humans:** you start with the Recruiting Hall and the Money Lender as well.
    - Head start becomes 61 plus the wall (was 46).
    - In the doc, "head start" is the normal price of the buildings and units a side starts with. Everyone still starts with the normal 10 gold.
  - **Orcs' pools:** each round they get +1 tick alternately on the Berserkers' pool and the Wolf Riders' pool, Berserkers first.
  - **Income:**
    - The Orcs get 2 × round + 1 gold.
    - You get 1.5 × round + 1 gold, rounded down (an assumption to confirm).
    - These replace the normal random income.
  - **Orcs' AI:** it prioritises Berserkers and Wolf Riders and buys everything else by its usual rules. This replaces the Starting positions plan: raiders only, in twos, no economy, no big units before round 10.
- **D3. Undead 1, protect Dracula:** Dracula always comes out last in your deck. There is no deck-position choice.

### Numbers the doc leaves open

Each value below is a first guess, to be tuned with the sim (section 5) and by playing.

| Map | What's open | Suggested first value |
|---|---|---|
| Humans 3 | Wall health and prices | As in the doc: 5 / 10 / 15 / 20 health for free / 5 / 10 / 20 gold |
| Elves 3 | How long a night lasts | The usual length of a normal fight at that round, measured by the sim |
| Orcs 1 | How much slower your pools grow | One round slower per tier, the same rule as Undead 3 |
| Orcs 2 | Gold for a win and for a streak | +1 for a win, +1 more for each win in a row, at most +5. A loss resets it |
| Orcs 3 | Grave health | 6, with Fast |
| Undead 3 | Fortress's extra gold | +5 a round, as the doc says |
| Mages 1 | The Golem's parts | Pick 1 of 3 after each fight from: +1 attack, +2 health, Armor 1, Taunt, Immune 1, Regenerate 1, Cleave, Leech 1 |
| Mages 3 | Inferno's growth, and rounding on interest | Interest rounds down. Inferno gets +1 gold a round on top of the last (+10 by round 10) |
| Fortress 1 | How the Orcs get stronger with each win | +3 gold in the round after each win |
| Fortress 2 | Fights an egg must survive to hatch | 3 |
| Fortress 3 | How equal the halves must be | Within the price of your cheapest unit |
| Dungeon 3 | How a round scores against three groups | You win the round only by beating all three. Survivors carry on with no healing |
| Inferno 1 | Whether your normal pool growth still runs | It stops: the ticks you choose replace it |
| Inferno 2 | What burning a unit building does to its pool | The pool is kept, and grows again once they rebuild |

## 2. How it fits the code

The campaign builds on what the tutorials already do. `Core/Play/Tutorials.cs` has `TutorialDef` (who plays whom, points, scripted opponent) and `TutorialAI` (Buy/Build steps with from/until/max). `Unity/HommageTutorial.cs` handles the tips, locks and on-device progress.

- **Map definition (data).** `Core/Play/Campaign.cs` holds a `CampaignMap` per game, in the same style as `TutorialDef`. It holds:
  - the id, title, briefing and lesson;
  - your faction and hero, and each enemy's faction, hero and AI profile;
  - points to win, or another victory rule;
  - each side's starting buildings, extra buildings, units and gold;
  - the set calendar for each round: battlefield, daily event, the camp and item offers per side, and merchant items;
  - which buildings are allowed, unit and item changes, and the map rules.
- **Set calendar.** `Game.BeginRound` checks the map before it draws at random. The enemy takes its set mercenary and item, and chooses for itself at the merchant. After the last set round, the draws are random again, as the doc says.
- **Starting positions.** Applied before round 1, as the Starting positions tab says:
  - Starting units don't use a pool.
  - A starting building's pool begins at 1.
  - Rounds, income and the calendar still start at round 1.
- **Map rules.** An `IMapRule` interface with hooks that Game and Fight call:
  - events: round start, fight start, a unit dies, fight end;
  - checks: scoring, targeting, whether a purchase is allowed.

  Each mechanic is one rule class with its own tests. Nothing runs unless a map switches it on, so skirmish, online games, the sims and AI training stay exactly as they are.
- **Unit and item changes.** A map can rename a unit and change its keywords (Blood Priest, Raiders, Loot Runners, Vampire Hunters, Egg Thieves). It can add map-only pieces (Wall, Gravestone, Hydra Egg, Dracula, Golem) and change an item (Sun Banner on tier 3 for the Elves).
- **Enemy AI.** The Expert (`SearchAI`) plays with the map's doctrine (`Core/AI/Doctrine.cs`). Doctrines already support never-buy lists, "only from round N" and value leans. Simple plans can use scripted `TutorialAI` steps instead.
- **Progress and unlocks.** Saved on the device like tutorial progress. Humans unlocks Elves and Orcs, in either order. Both unlock Undead. Undead unlocks Mages, Dungeon and Fortress, in any order, and all three unlock Inferno.
- **Screens.**
  - A campaign screen: 8 factions × 3 games, each shown as locked, open or beaten.
  - A briefing for each map: its point, what's special, and what's set.
  - Banners for map rules during play, and a victory or defeat screen that leads to the next map.
  - It replaces the Tutorials menu and removes the tutorial locks, so skirmish has every faction and difficulty from the start.
  - Starting a skirmish before Humans 1 asks: "Are you sure you want to skip the tutorial level of the campaign? We suggest you play it first."
- **Sim.** `--campaign <map>` plays a map with the Expert in your seat and reports win rate, rounds, and whether the map's lesson came up. For example: wall upgrades bought, Spotter shots, eggs hatched. Each player choice the AI can't make yet gets a simple default, such as splitting fronts by value or choosing ticks for the lowest tier.

## 3. What each map needs

Size is relative effort: S = small, M = medium, L = large. "Enemy AI" means new doctrine switches (section 4).

| Map | Needs beyond the framework | Size |
|---|---|---|
| Humans 1: training match | Allowed-buildings list. Arthur may skip tier 3. Enemy AI: one new thing at a time, no Swordsmen before round 5 | S |
| Humans 2: blood priests | Blood Priests (Leech 1 / Leech 2 instead of Heal, new name). No Workshop | S |
| Humans 3: border raid | The Wall (0 attack, Shield, Taunt, three health upgrades bought in a new shop row). Every enemy attacks it while it stands. Raiders (Horde). Income set per side, and the Orcs' alternating pool ticks (D2) | M |
| Elves 1: dragon hunt | The enemy's tier 5 pool grows twice as fast, and its AI leans on Dragons (D1) | S |
| Elves 2: wild magic | A random buff and a random debuff on every unit at the start of each fight, reusing the Mages Guild's picks. Sun Banner change | S |
| Elves 3: until dawn | Fight turn limit. Endless horde (R4). Win the fight if you are still standing | M |
| Orcs 1: hired blades | One Guild row shared by both clans (R7). Slower pools | M |
| Orcs 2: plunder | Streak gold. Loot Runners: a sack worth 2 gold on the first kill, and they flee after one attack | M |
| Orcs 3: smash the graves | Gravestones: summon a Skeleton, rest a turn, Fast, can be attacked | M |
| Undead 1: protect Dracula | Dracula as a unit (your only tier 5), always last in your deck (D3). You lose the fight if he dies. Vampire Hunters (Leech does nothing to them) | M |
| Undead 2: the first graves | Enemies you kill rise as Skeletons on your side for that fight | M |
| Undead 3: spare parts | Two corpses per kill. Pools one round slower. Parts for the first kill of each upgraded Fortress tier. Enemy +5 gold. Enemy AI: steady ratio, early upgrades | M |
| Mages 1: build a Golem | A Golem that counts as tier 5, with a part chosen after every fight (new choice screen) | L |
| Mages 2: unfading magic | Buffs and debuffs aren't used up | S |
| Mages 3: the great spell | A savings vault with 10% interest. Win at 200 saved, lose at 6 losses, no points. Inferno's growth | L |
| Dungeon 1: the heist | A retreat steals 1 gold. Enemy AI: spends about half | S |
| Dungeon 2: tight tunnels | 3-card table. When it is full, the back card attacks instead (R5). Enemy AI: finishes Horde stacks | M |
| Dungeon 3: the maze | The enemy army in 3 groups, fought one after another with no healing between (R6) | L |
| Fortress 1: holding the swamp | Higher income for you. The Orcs grow with each win | S |
| Fortress 2: guard the nest | Hydra eggs that can't fight and hatch after N fights. Egg Thieves (Harpies go for eggs unless Taunt stops them) | M |
| Fortress 3: two fronts | Split into two equal halves before each fight, two fights, scoring. The enemy splits too. Enemy AI: buys in twos | L |
| Inferno 1: out of the earth | Two enemies with a merged deck (the "coalition"). 1.5× income. You choose ticks for a tier each round | L |
| Inferno 2: the outskirts | Coalition. Burn one enemy building after each fight | M |
| Inferno 3: the grand finale | Coalition of three. Two cities with shared gold and separate units, merged in the fight. A button to switch cities | L |

**The coalition (Inferno).** Side B becomes a group of enemies. Each has its own player state, AI, buildings, hero and items, and its bonuses reach only its own faction's units. Before each fight their decks are shuffled into one, which plays one card a turn like a single enemy. Points and income work per side. Two cities in Inferno 3 reuse the same idea on your side.

## 4. Enemy AI behaviours to add

Doctrine switches, each tested on its own:

- **Spend limit:** spend at most a share of its gold (Dungeon 1: about half).
- **Never save:** spend everything every round (Elves 3, Mages 3).
- **One new thing at a time:** at most one new unit type a round (Humans 1).
- **In pairs:** buy units two at a time (Fortress 3 fronts).
- **Finish Horde stacks:** finish each stack before starting another (Elves 3, Dungeon 2).
- **Steady ratio:** buy across all tiers and upgrade at once (Undead 3).
- **Take what you leave:** hire the mercenary the player didn't take (Orcs 1).
- **Shared plan:** coalition enemies split roles, e.g. Dungeon holds the front while Undead fight behind (Inferno 1).
- **Rebuild rule:** rebuild a burnt building only if units wait in its pool (Inferno 2).

Existing doctrine fields already cover the rest of the Starting positions tab's enemy plans: never-buy lists, "from round N" and leaning toward a unit. That includes D1 (Dragons first) and D2 (Berserkers and Wolf Riders first).

## 5. Testing and difficulty

- **Rules:** EditMode tests for every map rule, in the style of `RedesignJan1Tests.cs`. One more test checks that a normal game never calls a map rule.
- **Skirmish unchanged:** the existing tests and the sims keep running without map rules. The AI isn't retrained for the campaign.
- **Each map in the sim:** 200 games with the Expert in your seat. This gives win rate, game length, and how often the lesson comes up.

  First-guess targets for the Expert (the user decides):

  | Campaign | Expert win rate |
  |---|---|
  | Humans 1 | 95% |
  | Humans 2–3 | 85–90% |
  | Elves and Orcs | 75–85% |
  | Undead | 70–80% |
  | Mages, Dungeon, Fortress | 65–75% |
  | Inferno | 60–70% |

  The doc's head starts are the first thing to tune.
- **Playtests:** an APK to OneDrive after each phase, as with the game builds.

## 6. Phases

Each phase ends with tests passing, sim numbers for its maps, an APK and the docs updated. The docs are the campaign doc's status lines and a campaign section in the almanac.

0. **Decisions.** The user answers the questions in section 7 and the open numbers in section 1.
1. **Framework and the tutorial replacement.** Map definitions, set calendar, starting positions, map-rule hooks, unit changes, progress, the campaign screens and `--campaign` in the sim. Then Humans 1 and Humans 2. The old tutorials and locks come out, and the skip prompt goes in.
2. **Humans 3, Elves and Orcs.** The Wall, wild magic, dawn, the shared Guild, streak gold with Loot Runners, and gravestones.
3. **Undead.** Dracula on the table, rising Skeletons, and spare parts.
4. **Mages, Dungeon and Fortress.** The small maps first: unfading magic, the heist, the swamp. Then the 3-card table and the nest. Then the large ones: the Golem, the great spell, the maze, two fronts.
5. **Inferno.** The coalition, then Inferno 1, 2 and 3 (two cities last).

## 7. Questions for the user

1. **Difficulty:** a campaign difficulty setting (e.g. Easy, Normal, Hard as different AI levels), or one fixed difficulty per map?
2. **Art:** where the new looks come from (altered units, the Wall, gravestones, eggs, Dracula, the Golem and its parts).
3. **R4 to R7** in section 1, and the open numbers. R1 to R3 are decided (D1 to D3).
4. **Humans 3 income:** should 1.5 × round round down (assumed) or up? And does the +1 apply from round 1, or from round 3 as in a normal game?
5. **The doc's "Still to decide":** check the item picks after tomorrow's item, event and battlefield review.
6. **Branch:** build the campaign on its own branch from `dungeon-fortress` (suggested), or somewhere else?
