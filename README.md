# Negative Health

A boss-fight mod for Slay the Spire 2. When a boss would die, it doesn't — it drops into a harmless **downed** state with its HP shown as a negative number, keeps taking damage, and self-destructs at the start of its next turn. Big numbers go boom.

## How it works

- Lethal damage on a boss (primary enemies only — minions are excluded) instead puts it into a downed state with `999,999,999` real HP and a negative HP offset, so damage keeps landing and the number keeps dropping.
- On the downed enemy's next turn, it self-destructs: a harmless effect that finishes it off for real.
- Native death and revival lifecycles are respected — revived enemies (e.g. Test Subject's later phases) clear buffs/debuffs and restore the HP they had before going downed.

## Current Features

### Downed State

- Bosses survive lethal damage in a harmless downed state instead of dying
- Downed enemies keep taking damage — overkill stacks into negative HP
- Self-destruct happens on the enemy's next turn, never instantly
- Kill-credit effects trigger on the downed hit, not the self-destruct: cards like Feed and The Hunt, relics like Gremlin Horn
- Enemy-applied player debuffs are removed when the applier goes downed (e.g. Ghost Knight's all-cards-ethereal)
- Enemy teammates behave correctly on the same turn: Axebot only goes downed when it's the last in stock, Kaiser Crab's other claw still applies plating, remaining minions are cleaned up with their boss

### Combat Visuals

- Negative HP is displayed as a real number on the health bar
- An unbounded dark "trail" grows left of the health bar to visualize how deep into negative HP the enemy is (logarithmic, so 10× overkill ≈ one extra bar width)
- The downed enemy's intent shows the Doom grave icon with no hover tooltip

### Safety

- Doesn't touch normal gameplay: enemies that natively survive lethal damage (e.g. Waterfall Giant's infinite-health phase) are left alone
- No multiplayer changes
- No custom art — everything reuses the game's own assets

## Installation

1. Install [BaseLib-StS2](https://github.com/Alchyr/BaseLib-StS2) (this mod requires BaseLib ≥ 3.4.10) — unzip its release into the same `mods` folder.
2. Make a folder called `mods` in the same directory as your `sts2.exe` — `Steam\steamapps\common\Slay the Spire 2` — if it doesn't exist already.
3. Unzip the contents of the release into that folder or a subdirectory within it.

## Building from source

```
dotnet build NegativeHealth.csproj
```

This copies the built `.dll` and manifest straight into the game's `mods/NegativeHealth/` folder (path is auto-discovered via `Sts2PathDiscovery.props`). To package a release zip:

```
bash scripts/package-release.sh
```

## Configuration

No settings yet. A BaseLib settings menu (downed-state eligibility, poison/doom triggers, etc.) is planned.

## Contribution

Bug reports and PRs are welcome. If you're unsure whether an idea fits, open an issue first. Known edge cases and their expected behavior are tracked in [`bugs.txt`](bugs.txt).
