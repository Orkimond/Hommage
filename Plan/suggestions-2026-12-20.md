# Undead balance suggestions (20 Dec 2026, about 40 simulated runs)

Baseline after your Undead changes, using the retrained main AI. Each faction's win rate against the other three:
Humans 62%, Elves 53%, Orcs 36%, Undead 49%.
Undead's matchups: vs Humans 14%, vs Elves 31%, vs Orcs **99%**.

All figures below come from 300 games per pairing, averaged over seeds 777 and 31337, with the main AI unless a line says otherwise.

## What the simulations show
- **Orcs can't reach Undead's back-row healer.** The Demilich survives 87% of fights against Orcs, but only 16% against Humans and 1% against Elves. Orcs have almost no Ranged units that get bought (the AI never buys Ogres; Rockthrowers make up 1% of Orc armies).
- **Raising the dead isn't the problem; healing is.** Allowing one raise per activation, or one raise per unit per fight, changes nothing (±1%). Restricting Revive to Horde stacks (so Grim and Reapers can't be healed) drops Undead to 33% overall, but to 0% against Humans.
- **Humans and Elves beat Undead with Spear and Ranged.** Pikemen make up 32% of Human armies against Undead, and their Spear strikes punish every Horde kill. Elves use Unicorns, Dragons and Ranged units.
- **Undead uses only five units:** Skeleton Warrior and Zombie (fodder), Abomination, Demilich and Grim/Reaper. Skeletons, Wights, Banshees and Liches go unbought; the AI builds the Lich building only to unlock the Demilich.
- **Other units that are bought mainly to unlock buildings:** Crossbowman, Priest, Woodsman, Pegasus, Wolf Rider and Ogre.

## List A: Undead changes (tested)
| Change | Undead overall | vs H / E / O | Verdict |
|---|---|---|---|
| Zombie cost 4 → 3 | 57% | 22% / 50% / 99% | **Best single fix for Humans/Elves**; doesn't touch Orcs |
| Skeleton Warrior cost 5 → 4 | 56% | 16% / 51% / 99% | Similar; mostly helps vs Elves |
| Skeleton Warrior health 2 → 3 | 53% | 11% / 44% / 100% | Helps vs Elves; the change vs Humans (14% → 11%) is within noise. Corrected: Spear only strikes its killer, so health can't add Spear deaths |
| Demilich Revive 3 → 2 | 44% | 9% / 26% / 95% | Hits Humans/Elves harder than Orcs |
| Demilich health 5 → 4 | 44% | 7% / 25% / 98% | Same problem |
| Grim Revive 2 → 1 | 36% | 1% / 13% / 93% | Too strong a nerf elsewhere |
| Revive heals Horde stacks only (rule) | 33% | 0% / 12% / 88% | Too strong a nerf |
| Wight/Banshee/Skeleton stat buffs | no change | | The AI doesn't buy them; needs a retrain to judge |

## List B: Orc changes (tested)
| Change | Orcs overall | Orcs vs H / E / U | Verdict |
|---|---|---|---|
| Berserker health 4 → 5 | 63% | 91% / 73% / 26% | Fixes Undead but breaks Humans |
| Berserker attack 2 → 3 | 68% | 95% / 74% / 37% | Same, worse |
| Mountain Troll health 6 → 7 | 46% | 80% / 53% / 2% | Doesn't help vs Undead |
| Warg Rider health 4 → 5 | 42% | 72% / 51% / 2% | Doesn't help vs Undead |
| Rockthrower attack 3 or Attacks 2 | 39–40% | 68% / 48% / 1–3% | The AI hasn't learned to buy it yet |
| Giant Ranged (instead of Half-Ranged) | 37% | 60% / 50% / 2% | Little effect |

## List C: combination with a short AI retrain (tested)
Zombie cost 3, Demilich Revive 2, Rockthrower attack 3, plus a 10-generation retrain:
- **Main AI:** Humans 64%, Elves 42%, Orcs 44%, Undead 51%. Undead vs Humans 5%, vs Elves 50%, vs Orcs 96%.
- **Strategy bank:** Orcs beat Undead about 61%.

Orcs and Elves are now even with Undead, but trained Undead still beats trained Orcs. Stats alone don't fix that matchup.

## List D: untested ideas that target the Orc matchup (my recommendations)
1. **Give Orcs a back-row answer.** Examples: Wolf/Warg Riders with "Mounted: may attack the last unit in the queue", or Rockthrower Pierce + Ranged at a lower building cost so it gets bought.
2. **Heavy breaks stacks.** When a Heavy unit kills the top of a stack, the leftover damage ignores the next member's Shield or Armor and can't be Revived that turn. Orcs are the Heavy faction, so this is targeted.
3. ~~Revive range~~ (withdrawn: Revive heals the front-most damaged stack when the caster activates, so range barely matters). Instead, Revive should trigger only when the unit attacks, per your rule; the code currently triggers it on every activation.
4. **Cap healing per fight.** For example, each Revive unit can heal at most 3× its Revive value per fight. This keeps Revive's identity but stops long fights from being won by attrition.
5. **Pikeman-style counterplay for Orcs.** Give Grunt or Berserker "Spear 1" against Horde only, or a Horde-only keyword (Trample: extra damage to stacks).

## List E: Undead changes to improve its other matchups and roster
1. Zombie cost 3 (tested: the biggest boost against Humans and Elves).
2. Make Wight/Banshee useful: for example, Wight "Flying, Horde" (flying pairs), or Banshee "Ranged" so it competes with the Demilich. Retrain to judge.
3. Lich: Revive 2 → Revive 1 with cost 8 → 7, so it's bought as a unit, not just a building step.
4. Skeleton: currently never bought. Make it free with Horde triples from round 1, or cost 1.

## List F: other things the runs flagged
- **Orcs** are the weakest faction overall (36%), and that's mostly the Undead matchup. Against Humans and Elves they're fine (60% / 48%).
- **Humans vs Elves** is 63/37 with the main AI.
- **Rarely bought base units** (bought mainly to unlock buildings): Crossbowman, Priest, Woodsman, Pegasus, Wolf Rider, Ogre, Skeleton, Wight, Lich. Consider letting buildings unlock without buying the base unit, or giving base units a distinct role.

## Round 2: faction buildings (20 Dec, after a 15-generation retrain)
All figures are each faction's win rate against the other three (H / E / O / U), with the main AI, 300 games per pairing, seeds 777 and 31337.

| Variant | H / E / O / U | H vs U | O vs U | Notes |
|---|---|---|---|---|
| Your design (10/20/30) | 77 / 51 / 26 / 46 | 89% | 9% | Humans' Barracks built 74% of games, round 13 |
| Barracks 35 | 70 / 54 / 29 / 47 | 87% | 9% | |
| **Barracks 40** | 66 / 55 / 31 / 48 | 84% | 9% | built 28%; recommended |
| Barracks 45 | 63 / 56 / 32 / 49 | 82% | 9% | built 17% |
| Orcs Bloodthirst (+2 max) | 75 / 50 / 30 / 45 | 89% | 10% | helps Orcs vs Humans/Elves, not vs Undead |
| Orcs Bloodthirst (+3 max) | 73 / 49 / 33 / 45 | 89% | 11% | |
| Orcs Grievous Wounds | 75 / 53 / 36 / 36 | 89% | **41%** | the only effect that fixes Orcs vs Undead |
| Elves first strike +2 | 68 / 70 / 22 / 40 | 89% | 9% | too strong |
| Elves Ranged +1 | 78 / 44 / 28 / 51 | 89% | 9% | AI rarely builds it |
| Undead Crypt (Horde +1 health) | 77 / 48 / 25 / 50 | 90% | 6% | |
| Undead Necropolis (Revive +1) | 75 / 51 / 25 / 49 | 84% | 5% | |
| Pairing I 15 / II 25 | 78 / 51 / 22 / 49 | 88% | 6% | worse for Orcs (they buy Pairing I in round 8) |
| A: Barracks 40 + Bloodthirst | 63 / 54 / 36 / 47 | 84% | 10% | |
| A + Wound keyword on Berserker | 57 / 54 / 49 / 40 | 84% | 34% | but Orcs beat Humans 79% (it also stops Human healing) |
| A + Wound on Zombie/Abomination | 60 / 54 / 36 / 51 | 76% | 10% | Undead "rot" stops Human healing; helps Humans vs Undead a little |
| A + Wound on all three | 54 / 54 / 49 / 43 | 76% | 34% | worst matchup 79%, best of all packages |

## Round 3: building cost search (20 Dec, after your picks)
Log: `TestResults/building-cost-search.txt`. Final costs (in GameRules):

| Faction | Pairing I | Pairing II | Unique | Bought (I / II / unique) |
|---|---|---|---|---|
| Humans | 19 | 20 | 40 (+1 health) | 72% @ r12.5 / 19% @ r15 / 34% @ r15 |
| Elves | 10 | 20 | 35 (first strike) | 56% @ r16 / 32% @ r17 / 50% @ r15 |
| Orcs | 5 | 20 | 30 (Bloodthirst) | 100% @ r5.6 / 18% @ r18 / 73% @ r15 |
| Undead | 4 | 12 | 25 (Pairing III) | 99% @ r10 / 73% @ r14 / 0% |

Result (main AI, 500 games per pairing, seeds 777 / 31337 / 4242): Humans 54–55%, Elves 50–51%, Orcs 49–51%, Undead 44–46%.
Counter cycle: Humans beat Undead 87–92%, Undead beat Orcs 83–85%, Orcs beat Humans 77–79%. All other matchups are 41–59%.

Readings:
- **Humans' Pairing I at 19 is the clearest signal.** Paired Pikemen are very strong (two Spear strikes), especially against Undead Horde stacks.
- **Orcs and Undead want Pairing I almost free:** their T1 units are their core early bodies.
- **Pairing II is bought rarely, except by Undead (Horde triples).**
- **Undead never buy T3 units, so Pairing III is never built at any price.** It needs a different effect, or better Wights and Banshees.
- **The cycle needs unit or keyword changes.** Next candidates: Humans vs Undead (Spear vs Horde), Orcs vs Humans (Bloodthirst plus Wound on Warg Riders), Undead vs Orcs.

## Round 4: heroes and items (20 Dec, after a 40-generation retrain; 80,000 games, seeds 777 + 31337)
Faction totals (main AI): Humans 29%, Elves 37%, Orcs 56%, Undead 78%. Matchups: Humans beat Elves 58%; Orcs beat Humans 91%; Undead beat Humans 82%, Elves 69%, Orcs 83%.

**Heroes** (win rate against other factions; heroes are assigned at random, so these are fair comparisons within a faction):

| Faction | Hero A | Hero B |
|---|---|---|
| Humans | Gwendalyn 34% | Arthur 23% |
| Elves | Galadriel 51% | Smaug 24% |
| Orcs | Grog 61% | Bob 52% |
| Undead | **Dracula 93%** | Witch King 63% |

**Items:** win rate when taken minus win rate when the other offered item was taken (picks are random, so this is a crude causal effect; ±0.8 points for T1-T3, ±1.4 for T4). It is relative to whatever it was offered against.

| Tier | Item | Effect |
|---|---|---|
| T1 | Whetstone | +6.8 |
| T1 | Golden Goose | +2.5 |
| T1 | Tree of Plenty | -3.7 |
| T1 | Golden Compass | -5.6 |
| T2 | Scroll of Attack | +6.4 |
| T2 | Mystic Watch | +1.3 |
| T2 | Gold Pile | -1.2 |
| T2 | Elven Bread | -6.5 |
| T3 | Golden Fleece | +2.3 |
| T3 | Gold Pouch | +0.8 |
| T3 | Holy Water | 0.0 |
| T3 | Cornucopia | -3.1 |
| T4 | **Getafixian Potion** | **+15.2** (Orcs +21) |
| T4 | Ironshield | +1.2 |
| T4 | Great Attractor | -3.5 |
| T4 | Golden Helm | -5.2 |
| T4 | **Big Axe** | **-12.2** |
| T5 | all | not enough data: only ~30 games reached round 20 |

Readings:
- **Dracula is the biggest problem.** Reapers with Leech 1 that grow from round 1 make the T5 rush much stronger.
- **Arthur and Smaug are weak.** Arthur's build order slows him more than early Knights and Swordsmen help. Smaug's single Dragon with +1/+2 per extra copy is worth less than more Dragons plus Elder Dragons.
- **Items that make your many cheap units better win** (Getafixian, Whetstone, Scroll). Economy items that need a long game lose (Elven Bread, Cornucopia, Tree of Plenty, Golden Compass), because games mostly end by round 15-18.
- **T5 items are almost never offered.** Consider item rounds at 3/6/9/12/15.

## Round 5: overnight tuning (20-21 Dec). Logs: TestResults/overnight-tuning.txt and overnight-tuning-cycle2.txt

Pipeline:
1. Retrain the AI (30 generations).
2. Hero numbers.
3. Faction building costs.
4. Retrain (20).
5. Unit building costs.
6. Retrain (15).
7. Fine-tune the hero numbers.
8. Retrain (15).
9. Faction building costs again.
10. Retrain (15).
11. Unit building costs again.

| Tuned value | Start | Final |
|---|---|---|
| Arthur start gold | +1 | **+6** |
| Gwendalyn start gold | -4 | **-5** |
| Smaug Dragon building | +1 | **+2** |
| Dracula T5 / T5.5 buildings | +1 / +0 | **+9 / +7** (on top of the Reaper building 16) |
| Humans Pairing I / II / unique | 15 / 20 / 40 | 15 / **24** / **45** |
| Elves | 10 / 20 / 35 | **15** / **17** / **34** |
| Orcs | 9 / 15 / 30 | **6** / 15 / 30 |
| Undead | 8 / 12 / 20 | **4** / 12 / 20 |
| Unit buildings | | Pikeman 6->5, Swordsman 7->6, Knight 11->10, Ironkin 7->8, Dragon 15->14, Berserker 7->8, Abomination 8->9, Lich 9->8 |

Final result (main AI, 3 seeds x 1000 games per pairing): Humans 47%, Elves 52%, Orcs 48%, Undead 54%. **Worst matchup 67.8%** (Elves beat Undead).

The other matchups:
- Humans beat Elves 66%.
- Orcs beat Humans 62%.
- Undead beat Orcs 68%.
- Undead beat Humans 62%.
- Elves vs Orcs 53/47.

Heroes: Gwendalyn 44%, Arthur 49%, Galadriel 52%, Smaug 51%, Grog 51%, Bob 45%, Dracula 50%, Witch King 58%.

How often each faction building is bought (Pairing I / II / unique):

| Faction | Pairing I | Pairing II | Unique |
|---|---|---|---|
| Humans | 27% | 80% | 23% |
| Elves | 20% | 54% | 54% |
| Orcs | 100% | 70% | 64% |
| Undead | 57% | 9% | 16% |

Learned item preferences (first pass, noisy):
- Humans favour Scroll of Attack and Tree of Plenty.
- Elves favour Mystic Watch and avoid Big Axe, Gold Pile and Whetstone.
- Orcs favour Whetstone.
- Undead favour Gold Pouch and Tree of Plenty, and avoid Big Axe, Terracotta Army and Scroll of Attack.

Still open:
- **Dracula's surcharges are large** (T5 building 16 + 9 = 25). It might be cleaner to change his effect instead (e.g. Grim Leech 1).
- **Bob trails Grog by 6 points** and has no tunable number.
- **Witch King** is the strongest hero (58%).
- **Undead almost never build Pairing II or III.**
- **Elves vs Undead and Undead vs Orcs** are the two matchups at 68%.

## Round 6: Leech 1 rebalance and skipped units (21 Dec). Logs: TestResults/tuning-cycle3-leech1.txt and unit-buff-tests.txt

**Rebalance:** Dracula T5 +1 / T5.5 +5; Orc Pairing I 3; buildings Crossbowman 6, Dwarf 2, Skeleton Warrior 7, Abomination 8.
Factions 49-52%, worst matchup 71%.

**Which units the AI skips** (bought in % of games):

| Faction | Units |
|---|---|
| Humans | Heavy Swordsman 0%, Priest 12-45% |
| Elves | Pegasus 0%, Sniper 0-1%, Longbowman 17% |
| Orcs | Ogre 0%, Ogre Rockthrower 8-18% |
| Undead | Banshee 0%, Skeleton 0-6%, Lich 3-11% |

Not skipped: Crossbowman (100%), Arbelist (100%, the most-fielded Human unit), Archpriest (88-93%), Zombie (100%), Abomination (72%).

**Why:** each tier's bank is shared by its two units, and the bank, not gold, is usually the limit. So when the upgraded unit is better value per bank slot, the base unit is never worth a slot (Priest, Pegasus, Ogre, Skeleton). When the upgrade adds little for its cost plus a second building, the upgrade is skipped (Heavy Swordsman +2 health for +4 gold, Banshee, Sniper).

**Arthur experiments** (no retrain, 800 games per pairing):

| Arthur | Win rate | Crossbowman bought |
|---|---|---|
| +6 gold, build in order (current) | 50% | 100% |
| +0 gold, build in order | 25% | 100% |
| +0 gold, any order | 42% | 49% |
| +6 gold, any order | 73% | 49% |

The build-order rule costs Arthur about 17 points, which the +6 gold makes up. Without the rule, the AI skips Crossbowmen half the time and rarely buys Priests. So it's both: the forced T2/T3 buildings cost tempo, and what they unlock (Crossbowman, Priest) isn't worth much to him.

**Buff bundles** (each with its own 8-generation retrain, 600 games per pairing, one seed; about ±3 points of noise; a control with no buffs had the same retrain):

| Bundle | Faction win rate | Bought (control -> bundle) | Verdict |
|---|---|---|---|
| Humans: Crossbowman Pierce, Priest Heal 2, Heavy Swordsman Armor 2 | 52% -> 47% | Priest 12->1%, Heavy Swordsman 0->0% | not adopted; Pierce copies the Arbelist |
| Elves: Pegasus 3 attack, Longbowman 3 health, Sniper First Strike 1 | 48% -> 49% | **Longbowman 17->32%**, Pegasus 0, Sniper 0->1% | Longbowman health works |
| Orcs: Ogre 3 health, Rockthrower cost 10 | 47% -> 51% | Rockthrower 8->15%, Ogre 0 | Rockthrower cost works; Ogre still skipped |
| Undead: Skeleton cost 1, Banshee Wound, Lich Revive 2 | 54% -> 55% | **Skeleton 0->30%**, **Banshee 0->13%**, Lich 11->8% | Skeleton and Banshee work |
