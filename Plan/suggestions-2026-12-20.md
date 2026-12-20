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
| Skeleton Warrior health 2 → 3 | 53% | 11% / 44% / 100% | Helps vs Elves, hurts vs Humans (more Spear deaths) |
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
3. **Revive range.** Revive heals only the stack directly in front of the caster, not the first damaged stack anywhere. A Demilich hiding at the back then can't keep the front line alive.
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
