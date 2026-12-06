# The `.ruserpl2` replay format

What is known about R.U.S.E. replay files, worked out from real replays. Byte order is little
endian unless noted. "Unknown" means the field is read and shown, but its meaning is not clear yet.

## Overview

A replay does **not** record what happened. It records the starting state of the match and every
order the players gave. The game replays the match by running its own simulation again with the
same random seed and the same orders (deterministic lockstep). So there are no unit positions,
kills or scores over time in the file.

```
0x0000  file header (72 bytes)
0x0048  info block (starts with its own size; 1360 bytes in the sample)
0x0598  zlib stream (78 DA ...), payload below
 ...    zero padding up to the end of the file
```

## File header (0x00–0x47)

| Offset | Size | Meaning | Certainty |
|---|---|---|---|
| 0x00 | 4 | Signature `SAV0` | confirmed |
| 0x04 | 4 | Unknown | unknown |
| 0x08 | 4 | Unix timestamp A (before the match; maybe the build date of the game) | unknown |
| 0x0C | 4 | Check value A | unknown |
| 0x10 | 4 | Unix timestamp B (a few hours before A) | unknown |
| 0x14 | 4 | Check value B | unknown |
| 0x18 | 4 | File size | confirmed |
| 0x1C | 4 | File size minus 72 (size after the header) | confirmed |
| 0x20 | 4 | Size of the unpacked payload | confirmed |
| 0x24 | 4 | Unknown, maybe a format version | unknown |
| 0x28 | 4 | Unknown | unknown |
| 0x2C | 4 | Unknown, candidate for a map ID | unknown |
| 0x30 | 4 | Unknown, candidate for a map ID | unknown |
| 0x34 | 16 | Checksum, maybe MD5 | unknown |
| 0x44 | 4 | Unknown | unknown |

The map name is not stored as text anywhere in the file.

## Info block (from 0x48)

Starts with a u32 holding its own size. After that come u32 values of unknown meaning and one
entry per human player: an 8-byte SteamID64 followed by the player name ending in a null byte.
The zlib stream starts right after the block.

## Payload (after inflating the zlib stream)

```
u32 state_size
u32 orders_size
state_size bytes   start state
orders_size bytes  order log
```

### Start state

Seven blocks, each `u32 length (big endian)` followed by a Python 2 pickle (protocol 2).
R.U.S.E. runs its game logic in an embedded Python 2 interpreter, and the start state is those
Python objects as pickled by the game.

| Block | Content |
|---|---|
| 0 | Counter (meaning unknown) |
| 1 | Game time at the start |
| 2 | Camps (`base.camp`) with team and alliance |
| 3 | Fixed building pads (`DalleBatimentDepot`, where supply depots are built) |
| 4 | Empty list (meaning unknown) |
| 5 | 8 bytes (meaning unknown) |
| 6 | Game state: launch action, game rules (`front.game_rules`), lobby rules (`leveldesign.launcheffetmap`), world (seed, number of players), camps with `online_data` (names, AI difficulty, ranked data), start points, pads |

Objects that the game tracks over the network are stored as `[class, id, state dict]`. The tools
never run pickle code: classes are only named, calls are kept as records.

### Order log

```
per turn:
  u32 turn number
  u32 unknown
  u32 block count
  per block:
    u16 block size (bytes after this field)
    u32 player slot
    u32 order count
    orders: u8 opcode + arguments
```

Known opcodes:

| Opcode | Arg bytes | Meaning | Certainty |
|---|---|---|---|
| 0x0C | 37 | Build on a fixed pad (supply depot): u32 camp, u32 building type, u32 sequence, f32 x, f32 y, f32 z, f32 yaw (radians), u32 pad ID, u32 unknown, u8 flag. Position and pad ID match the start state. | confirmed |
| 0x02 | 5 | Last order of a match, argument is the own camp; maybe leave/surrender | unknown |
| 0x03 | 8 | Twice in the first turn, first argument is the own camp | unknown |
| 0x0E | 8 | Two u32: a counter (0, 1, …) and the own camp | unknown |

An unknown opcode takes the rest of its block, so the reader never loses its place.
