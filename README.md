# R.U.S.E. Replay Viewer

Reads R.U.S.E. replay files (`.ruserpl2`) and shows what is in them with a label for every value:
players, Steam IDs, game rules, start positions, building pads and the full order log. Every value
says how sure its meaning is (confirmed, likely, unclear). German and English.

- **Viewer** (WPF, Windows 11 look, follows the Windows theme): finds the replays in your Steam
  folder on its own, opens files and folders by drag and drop, exports to JSON, XML, CSV, text or
  the clipboard.
- **CLI** (`ruse-replay`): the same information and exports on the command line.

The file format is described in [docs/FORMAT.md](docs/FORMAT.md).

![Overview of a replay](docs/screenshots/overview.png)

| Map sketch | Order log |
|---|---|
| ![Start points and building pads](docs/screenshots/map.png) | ![Recorded orders](docs/screenshots/orders.png) |

A replay holds the start state and every order, not the course of the match: the game simulates the
match again when you watch it. So the tools can show who played, the rules, start positions, building
pads and all orders, but not unit movements or the final score.

## Build and run

Needs the .NET 10 SDK.

```powershell
dotnet build RuseReplayViewer.slnx
dotnet run --project src/RuseReplay.Viewer
dotnet run --project src/RuseReplay.Cli -- list
```

## Viewer

- Replays are found in `Steam\userdata\<account>\21970` for every Steam account on the PC. More
  folders can be added with **Folder**; the list updates when new replays appear.
- Drag `.ruserpl2` files or folders into the window to open them.
- **Export** saves JSON, XML, CSV (one file for the values plus one per table) or text, or copies
  them to the clipboard. **Copy** puts everything on the clipboard tab-separated, ready for Excel.
- The globe button switches between Deutsch and English. The choice is saved; `--lang de|en` on the
  command line overrides it for one start.
- Shortcuts: F5 reload, Ctrl+O open, Ctrl+E export, Ctrl+F search, Ctrl+Shift+C copy.

## CLI

```text
ruse-replay list                                   replays found, newest first, numbered
ruse-replay folders                                folders that are searched
ruse-replay show latest --tab players              every value with its label
ruse-replay orders 1 --csv                         the order list
ruse-replay export 1 --format json --out match.json
ruse-replay export all --format csv --out C:\Exports
ruse-replay copy latest --format json              to the clipboard
```

`<replay>` is a path, a number from `list` (1 = newest) or `latest`. `--lang de|en` picks the
language; without it the `RUSE_REPLAY_LANG` environment variable or the Windows language is used.
`ruse-replay help` lists everything. Exit codes: 0 ok, 1 wrong usage, 2 read error, 3 nothing found.

## Projects

| Project | Content |
|---|---|
| `src/RuseReplay.Core` | Reader for the file format, safe pickle reader, labelled report, exporters, Steam folder search |
| `src/RuseReplay.Viewer` | WPF viewer |
| `src/RuseReplay.Cli` | Command line tool |

The pickle reader never runs code from a file: Python classes are only named, never imported or called.

## License

Copyright (C) 2026 DrakenRolle.

This program is free software: you can redistribute it and/or modify it under the terms of the GNU
General Public License as published by the Free Software Foundation, version 3 ([LICENSE](LICENSE)).
It is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the
implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.

R.U.S.E. is a game by Eugen Systems, published by Ubisoft. This is a fan-made tool, not affiliated
with or endorsed by them. No game files are included.
