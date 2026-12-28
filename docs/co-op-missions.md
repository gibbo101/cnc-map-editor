# Making a co-op mission for Tiberian Factions

A co-op mission is a Red Alert map that two or more players play together against the map's own
houses, over LAN. Its triggers and teams run as they do in the campaign, and the players win or lose
as one. You need Tiberian Factions installed, in a version that has co-op missions: its LAN lobby
then has a Co-op tab.

## Start the editor

1. Unpack the download anywhere and run `cncmap-editor`. Windows may warn that it doesn't know the
   program: choose More info, then Run anyway.
2. The first time, it asks for the game folder and your mods. It finds the Steam install by itself.
   Tick Tiberian Factions; the mods marked with a star bring their own buildings and units.
3. Loading takes some seconds. The choice is kept, and "Game and mods…" changes it.

## Start the map

- **A new map:** New…, then a theatre and a size.
- **A Tiberian Dawn map:** Open… its `.ini`, with its `.bin` in the same folder, and the editor offers
  to convert it. Ground, trees, Tiberium, walls, buildings, units, waypoints, houses and briefing
  come across, in Tiberian Factions' own types for GDI and Nod. Triggers and team types don't,
  because Red Alert's work differently. The editor lists what it left out, and your file stays as it
  is. Maps of 128 × 128 cells work too.

On the theatres Tiberian Factions adds (TDTemperate, Desert and Winter), the ground is Tiberian Dawn's:
its tiles start with `td`.

## Make it co-op

In Settings…, on the Co-op tab, tick "Co-op mission", set the number of players and pick the side each
one plays. The players are the houses Multi1, Multi2 and so on.

- **Starts:** place waypoint 0 for player 1, waypoint 1 for player 2, and so on. The lobby shows a
  seat for each.
- **What the players begin with:** nobody gets an MCV by itself. Give each player's house a base, an
  MCV or reinforcements.
- **Construction yards:** each faction has its own, and it decides what a player can build. The same
  goes for the MCV and helipad of every faction, and the war factory of the Allies and Soviets.

| Side | Construction yard | MCV | Helipad | War factory |
|---|---|---|---|---|
| Allies | `AFACT` | `AMCV` | `AHPAD` | `AWEAP` |
| Soviet | `SFACT` | `SMCV` | `SHPAD` | `SWEAP` |
| GDI | `TDGFACT` | `TDGMCV` | `TDGHPAD` | |
| Nod | `TDNFACT` | `TDNMCV` | `TDNHPAD` | |

- **Money and technology:** under Houses, set Credits and Tech level for each player. A tech level
  the map sets wins over the lobby's. Credits are in hundreds, so 50 is 5000.
- **Enemy houses:** give each its own Credits too, and leave the players out of its allies.
- **Removing single items:** on the Rules tab, `[TDOBLI]` with `TechLevel=-1` under it stops the Obelisk
  being built. Any rule from `rules.ini` can be changed this way for this one map.
- **Winning and losing:** the mission ends only by its triggers. It needs one with the action
  "Winner is..." and one with "Loser is...". Losing every building doesn't end it by itself.

The editor says after each save if a player has no start, or if no trigger wins or loses the mission.

## Play it

Save as `.mpr` in the folder the editor suggests, `Documents\CnCRemastered\Local_Custom_Maps\Red_Alert`.
A `.json` and a `.tga` of the same name appear beside it, and the game needs all three. In the game,
host a LAN game and pick the map on the Custom tab.

A co-op mission starts only when a person sits in every seat, so testing one takes as many players
as it has seats.

Save writes over the open map. The first time in a session, it keeps what the file held as `.bak`.
