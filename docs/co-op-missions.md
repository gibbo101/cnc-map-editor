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
  to convert it. Ground, trees, Tiberium, walls, buildings, units, waypoints, houses, briefing, teams
  and triggers come across, in Tiberian Factions' own types for GDI and Nod. The editor lists what it
  left out, and your file stays as it is. Play a converted mission through before you share it. Maps of 128 × 128 cells work too. Some of Tiberian Factions' buildings fill a cell more than
  Tiberian Dawn's, so in a tight base one may be moved a cell or left out. Construction yards and
  superweapon buildings go in first. The list names what was left out and where it stood.
- **Several maps in one (experimental):** see below.

On the theatres Tiberian Factions adds (TDTemperate, Desert and Winter), the ground is Tiberian Dawn's:
its tiles start with `td`.

## Put several maps into one (experimental)

This is new and has been tried on few maps, so save often and look the result over.

1. Open the first map. For a Tiberian Dawn one, tick "Put it in the top left corner" when converting,
   or it sits in the middle and leaves no room.
2. "Add map…" and choose the next one, from Tiberian Dawn or Red Alert. The editor looks for the place
   where the two meet and suggests laying one over the other there: ground that both show, or a Temple of
   Nod or another superweapon building that each has one of. It moves the open map if that needs room.
   When it finds neither, it suggests the first empty place. Change X and Y, or use the buttons, to put
   the map elsewhere.
3. Repeat. A map holds 126 × 126 cells.

Tiberian Dawn's three GDI finales, `SCG15EA`, `SCG15EB` and `SCG15EC`, are one battlefield seen from three
sides, with the Temple in the middle. Added in that order they make a map of 105 × 110 cells.

What to know:

- All the maps need the same theatre.
- Only the added map's playable area comes in, and the open map's playable area grows to hold it.
- Where the two overlap, the added map takes the place of what was there: ground, buildings, units and
  trees. Add the map whose version you want to keep last.
- If the editor suggests a place beside the open map for two you know belong together, start from the
  other one. The first may have lost the building they meet at.
- Waypoints keep their numbers where those are free, and the rest get new ones. The list says which.
  Set the players' starts, waypoints 0, 1 and so on, yourself.
- One house rebuilds its base in a map. An added base joins the open map's rebuild list when it belongs
  to the same house.
- Triggers and teams don't come in, and the open map keeps its name, briefing and other settings.
- The edges aren't blended. Unless the maps share their ground, rivers, roads and cliffs stop where they
  meet, so join or hide them by hand.
- Undo takes an added map out again in one step.

## Make it co-op

In Settings…, on the Co-op tab, tick "Co-op mission", set the number of players and pick the side each
one plays. The players are the houses Multi1, Multi2 and so on.

**Making a single-player mission co-op:** the tab also offers to give player 1 what the single player has:
units, buildings, teams, triggers, the win and the loss. Every player gets that house's credits, tech
level, edge and allies, and a start beside the single player's. Where the mission's teams already use waypoint 0,
1 and so on for their routes, those points get other numbers, so the starts can be moved freely. It is
one undo step. Then share it out: change the owner of what the others
should have, and for each of them add a trigger with "All Destroyed..." for their house and "Loser is...".

- **Starts:** place waypoint 0 for player 1, waypoint 1 for player 2, and so on.
- **Seats in the lobby:** the game counts every waypoint on the map as a seat, up to 8, so the lobby can
  show more seats than the mission has players. Leave the extra ones empty, without computer players.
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
  If your version of Tiberian Factions has it, there is a tick box there for an enemy whose harvests
  pay far more, as in Tiberian Dawn's own missions.
  Its factories stand idle until a trigger gives it "Production begins...", unless its IQ is 5 or more.
- **Removing single items:** on the Rules tab, `[TDOBLI]` with `TechLevel=-1` under it stops the Obelisk
  being built. Any rule from `rules.ini` can be changed this way for this one map.
- **Winning and losing:** the mission ends only by its triggers. It needs one with the action
  "Winner is..." and one with "Loser is...". Losing every building doesn't end it by itself.

The editor says after each save if a player has no start, or if no trigger wins or loses the mission.

## Play it

Save as `.mpr` in the folder the editor suggests, `Documents\CnCRemastered\Local_Custom_Maps\Red_Alert`.
A `.json` and a `.tga` of the same name appear beside it, and the game needs all three. In the game,
host a LAN game and pick the map on the Custom tab.

A co-op mission starts only when every player it is made for is there and no computer player is in the
lobby, so testing one takes as many people as it has players.

Save writes over the open map. The first time in a session, it keeps what the file held as `.bak`.
