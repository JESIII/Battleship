# Battleship

A two-player Battleship game. This repo holds two versions:

| Folder | What it is |
|---|---|
| `Project1` | the original C++ version (SFML). Multiplayer was never finished. |
| `Project2` | the C# port (`BattleshipCS`, WinForms, .NET 10) — **the playable one** |

## Screenshots

<p align="center">
  <a href="docs/screenshots/launch-menu.png"><img src="docs/screenshots/launch-menu.png" width="210" alt="Launch menu: local multiplayer, host, or join"></a>
  <a href="docs/screenshots/pass-and-play.png"><img src="docs/screenshots/pass-and-play.png" width="210" alt="Pass-and-play handoff screen"></a>
  <a href="docs/screenshots/ship-placement.png"><img src="docs/screenshots/ship-placement.png" width="210" alt="Placing ships with the ghost-ship preview"></a>
</p>
<p align="center">
  <a href="docs/screenshots/battle.png"><img src="docs/screenshots/battle.png" width="210" alt="Battle in progress: hits, misses, and score chips"></a>
  <a href="docs/screenshots/victory.png"><img src="docs/screenshots/victory.png" width="210" alt="Victory screen with the enemy fleet revealed"></a>
</p>

<p align="center"><sub>Launch menu &nbsp;·&nbsp; Pass &amp; play handoff &nbsp;·&nbsp; Ship placement &nbsp;·&nbsp; Battle &nbsp;·&nbsp; Victory</sub></p>

## Launching the game (Project2)

**Easiest:** double-click **`play.cmd`** in this folder. It builds the game and opens
the launch menu.

Other ways:

- From a terminal: `dotnet run --project Project2`
- In VS Code: press **F5** (configuration *"BattleshipCS: run (launch menu)"*,
  needs the C# Dev Kit extension).

## Playing

Starting the game opens a menu with three options:

1. **Local multiplayer** — two players share one computer (pass & play).
2. **Host a game over the network** — waits for an opponent on port 53000.
3. **Join a game** — type the host computer's IP address and connect.

### Local multiplayer (pass & play)

- Player 1 places their five ships, then a **pass-and-play screen** covers the board:
  Player 2 takes the computer over and clicks the button to get their own placement
  screen. Nobody sees the other player's ships.
- Ships go on the **bottom grid**; right-click rotates a ship before placing it.
- The battle then alternates. After every shot a **HIT!** or **MISS!** flash shows the
  result (your own half stays covered while it's up), and only then does the
  pass-and-play screen come up: the next player clicks their ready button before
  anything is shown — so both players look away while the other one is playing!
- Each grid has a **score chip** in its corner: how many hits and misses that side
  has scored so far.
- Ships are drawn as hulls (pointed bow, bridge, funnel); a sunk ship turns dark.
  Colors: **red** = hit, **yellow** = miss.
- Sound effects (fire, hit, miss, placement, clicks, win/lose) are synthesized in
  memory — no sound files needed. Set the environment variable `BATTLESHIP_SILENT=1`
  to mute.

### Network play

- One player clicks **Host** (or runs `BattleshipCS host`); the other clicks **Join**
  (or runs `BattleshipCS connect <host-ip>`). Both programs must be the same version.
- Both players place their ships, then the host fires first. Each window shows your
  own fleet on the bottom grid and your shots at the enemy on the top grid.

### Command line

```
BattleshipCS              open the launch menu
BattleshipCS local        straight to local pass & play
BattleshipCS host         host a network game
BattleshipCS connect IP   join a network game
```

## Requirements

- Windows with the [.NET 10 SDK](https://dotnet.microsoft.com/download)
  (Project1 additionally needs SFML and a C++ compiler).