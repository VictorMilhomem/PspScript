# PSPScript Language Tutorial

Welcome to **PSPScript** — a domain-specific game scripting language designed specifically for **Sony PlayStation Portable (PSP)** homebrew development. PSPScript compiles high-level, game-oriented `.psps` scripts into clean, static, zero-heap-allocation **C99** targeting `psp-gcc` (PSPSDK + SDL2) and desktop Linux/Windows for fast local testing.

---

## Table of Contents

- [What's New in v0.4](#whats-new-in-v04)
- [What's New in v0.2 (Migrating from v0.1)](#whats-new-in-v02-migrating-from-v01)
1. [Why PSPScript? (The PSP Hardware Model)](#1-why-pspscript-the-psp-hardware-model)
2. [Quick Start & CLI Workflow](#2-quick-start--cli-workflow)
3. [Game Configuration, Imports & Static Memory Budget](#3-game-configuration-imports--static-memory-budget)
4. [Type System & Game Primitives](#4-type-system--game-primitives)
5. [Variables & Static Memory Scopes](#5-variables--static-memory-scopes)
6. [Structs & Compile-Time Assets](#6-structs--compile-time-assets)
7. [Actors: Singletons & Static Pools](#7-actors-singletons--static-pools)
8. [Typed Message Passing (`message`, `on`, `send`)](#8-typed-message-passing-message-on-send)
9. [Game States & Transitions (`state`, `goto`)](#9-game-states--transitions-state-goto)
10. [Control Flow & Functions](#10-control-flow--functions)
11. [Built-In PSP Runtime Functions, Input & Standard Library](#11-built-in-psp-runtime-functions-input--standard-library)
12. [2D Camera, Tilemaps, Bitmap Fonts & Save Data](#12-2d-camera-tilemaps-bitmap-fonts--save-data)
13. [The Deterministic 4-Phase Frame Loop](#13-the-deterministic-4-phase-frame-loop)
14. [Complete Playable Examples](#14-complete-playable-examples)

---

## What's New in v0.4

PSPScript **v0.4** adds zero-heap runtime streaming and low-level I/O primitives designed for larger PSP games, custom engines, and procedural content:

| Feature | New Built-In Functions | Description |
| :--- | :--- | :--- |
| **Static-Slot Binary File I/O** (`psps_io.h`) | `file_open`, `file_read`, `file_write`, `file_read_all` | 8 static file slots (`sceIoOpen`/`Read`/`Write` on PSP relative to `EBOOT.PBP`, `FILE*` on desktop) reading/writing directly into fixed `[N]u8` arrays |
| **Streaming Dynamic Textures** (`psps_video.h`) | `dyn_texture_init`, `dyn_texture_upload`, `dyn_texture_draw` | 8 static `ABGR8888` streaming texture slots for procedural graphics, custom framebuffers, or streamed spritesheets |
| **Byte-Buffer Text & Custom Fonts** (`psps_video.h`) | `draw_text_bytes`, `set_bitmap_font` | Draw NUL-terminated strings directly from `[N]u8` buffers, or install a custom 2-plane (foreground + drop-shadow) proportional 8×16 bitmap font |
| **Music & Raw 8-bit PCM Audio** (`psps_audio.h`) | `play_music`, `stop_music`, `play_pcm_s8`, `play_pcm_music_s8` | Play baked music tracks or stream/synthesize raw signed 8-bit PCM SFX & looping BGM from static byte buffers |
| **Installer & Updater Scripts** | `./install.sh`, `./update.sh` | One-command self-contained compiler + bundled VS Code extension install and atomic updates |

---

## What's New in v0.2 (Migrating from v0.1)

PSPScript **v0.2** streamlines everyday PSP game code with unified `for` loops, built-in `rect` geometry helpers, bare module imports, and a bundled Standard Library (`StdLib/`).

| Area | v0.1 | v0.2 |
| :--- | :--- | :--- |
| **Loops** *(breaking)* | `while cond { ... }` | `for cond { ... }` (Go-style), `for i in start..end { ... }`, and `break` (`while` removed) |
| **Imports** | Relative paths only (`import "shared/math.psps"`) | Adds bare module imports (`import input`, `import collision`, `import "collision"`) with local override & `StdLib/` fallback |
| **Standard Library** | Manual boilerplate for button bitmasks & 2D shapes | Bundled zero-allocation `StdLib/input.psps` (`BTN_*`, `dpad_vector()`) and `StdLib/collision.psps` (`AABB`, `Circle`) |
| **`rect` Geometry** | Manual AABB math (`check_aabb(...)`) | Built-in `r.overlaps(other)`, `r.contains(point)`, and read-only `r.center` |
| **Enums & `match`** | Integer constants + `if`/`else if` chains | First-class nominal `enum` (`Season.Spring`) and exhaustive `match` statements |
| **Baked Tilemaps** | Manual `[N]u8` arrays + `draw_tilemap(...)` | Compile-time Tiled (`.tmx`/`.tmj`) baking via `asset map = tilemap(...)` with multi-layer draw, collision queries, and opt-in `mutable: true` |
| **Audio (`WAV` → PCM)** | Not available | Compile-time `.wav` baking via `sound(...)` / `music(...)` + zero-heap SDL2 8-SFX / 1-BGM mixer (`psps_audio.h`) |
| **Imported Assets** | Resolved relative to entry directory only | Resolves relative to the declaring file first, then falls back to entry directory |

### Quick Migration Examples

```pspscript
// v0.1: manual loop, manual button bitmasks, manual AABB helper
global var BTN_LEFT: int = 64
var y: f32 = 20.0
while y < 250.0 {
    draw_rect({ 239.0, y, 2.0, 10.0 }, #263859)
    y += 20.0
}
if check_aabb(ax, ay, aw, ah, bx, by, bw, bh) { ... }

// v0.2: StdLib bare import, range `for`, and built-in `rect` helpers
import input

var dir: vec2 = dpad_vector()
for i in 0..12 {
    draw_rect({ 239.0, 20.0 + (i * 20), 2.0, 10.0 }, #263859)
}
var a: rect = { ax, ay, aw, ah }
var b: rect = { bx, by, bw, bh }
if a.overlaps(b) {
    var mid: vec2 = a.center
}
```

---

## 1. Why PSPScript? (The PSP Hardware Model)

The PlayStation Portable runs on a 32-bit **Allegrex MIPS32** CPU (up to 333 MHz) with a **480×272** screen, a hardware **single-precision FPU** (`float`), **32 MB / 64 MB of unified RAM**, and **no virtual memory**.

On hardware without virtual memory, frequent `malloc`/`free` calls fragment RAM and cause crashes. PSPScript prevents this by design:

- **Zero dynamic heap allocations**: Every actor pool, mailbox, and arena lives in fixed-size static `.bss` memory.
- **Safe generational handles (`ref<T>`)**: Actors are referenced through 32-bit `(index, generation)` handles instead of raw pointers, preventing dangling-pointer crashes when an actor is destroyed.
- **First-class game primitives**: `vec2`, `vec3`, `rect`, `color`, and `timer` are built directly into the language and compiler.
- **Hardware single-precision math**: Floating-point literals automatically emit C `f` suffixes (`0.5f`) so the Allegrex FPU executes them in hardware rather than slow software `double` emulation.

---

## 2. Quick Start & CLI Workflow

Create a file with the `.psps` extension (for example, `examples/pong/main.psps`), then run the PSPScript compiler:

```bash
# 1. Full build: parse, type-check, emit build/out.c, and package build/EBOOT.PBP via Podman/Docker
dotnet run -- examples/pong/main.psps

# 2. Fast desktop preview on Linux (generates build/out.c and compiles build/game_desktop with SDL2)
dotnet run -- examples/pong/main.psps --c-only --desktop && ./build/game_desktop

# 3. Validate syntax, types, and static RAM budget without emitting C code
dotnet run -- examples/pong/main.psps --check --dump-ast
```

> **Tip (Global Install & VS Code Extension):** Run `./install.sh` to install the self-contained `pspscript` CLI and bundled VS Code extension (`vscode-pspscript/`) automatically, and `./update.sh --pull --test` to update later:
> ```bash
> ./install.sh
> ```

---

## 3. Game Configuration, Imports & Static Memory Budget

### Splitting Projects & Importing Standard Library Modules (`import`)

Large games can be split across multiple `.psps` files—and import bundled Standard Library modules—using top-level `import` declarations:

```pspscript
import collision             // Bare StdLib module (unquoted identifier)
import "collision"           // Bare StdLib module (quoted string)
import "shared/math.psps"    // Relative path
import "actors/paddles"      // '.psps' extension is optional
```

- **Relative paths** (containing `/` or `\`, or starting with `.`) are resolved relative to the file containing the `import`.
- **Bare module names** (no path separators and no leading `.`) resolve in order:
  1. `<importingFileDir>/<name>.psps` — allows project-local overrides.
  2. Bundled `StdLib/<name>.psps` — resolved from the compiler's `StdLib/` directory.
- **Deduplication & cycle checks**: Diamond imports (multiple files importing the same local or `StdLib` module) are automatically deduplicated (`#pragma once` semantics), and circular imports are reported at compile time.
- **Assets in imported files**: `asset` paths declared inside an imported module resolve relative to the file that declared them first, falling back to the entry file's directory.

### Game Configuration (`game`)

Every `.psps` program can declare a `game` block to configure the PSP `EBOOT.PBP` metadata, XMB artwork, static RAM budget, and desktop preview settings:

```pspscript
game "StarDust PSP" {
    id: "STDS00001",
    version: "01.00",
    ram_budget: 16MB,
    extra_ram: true,
    fps: 60,
    entry: Gameplay,
    window_scale: 2,
    icon: "assets/icon.png",
    background: "assets/bg.png",
    overlay: "assets/overlay.png"
}
```

| Key | Value Type | Default | Description |
| :--- | :--- | :--- | :--- |
| `id` | `string` (1–9 `A-Z0-9`) | `"PSPS00001"` | PSP `DISC_ID` in `PARAM.SFO` and save data folder ID (`PSPS_SAVE_GAME_ID`) |
| `version` | `string` | `"01.00"` | `APP_VER` stamped into `PARAM.SFO` |
| `ram_budget` | size (`KB`/`MB`) or `int` | `16MB` | Static RAM ceiling verified at compile time |
| `extra_ram` | `bool` | `true` | Enables `MEMSIZE=1` (64 MB on PSP-2000+); set `false` for strict 32 MB PSP-1000 compatibility |
| `fps` | positive `int` | `60` | Target frame rate |
| `entry` | state `IDENT` or `string` | First `state` | Starting game state entered at boot (validated at compile time) |
| `window_scale` | `int` (`1..4`) | `2` | Desktop SDL2 preview window scale (`psps_video_init_scaled`) |
| `icon` | PNG path `string` | `NULL` | XMB `ICON0.PNG` (recommended `144×80` PNG) |
| `background` | PNG path `string` | `NULL` | XMB `PIC1.PNG` (recommended `480×272` PNG) |
| `overlay` | PNG path `string` | `NULL` | XMB `PIC0.PNG` (recommended `310×180` PNG) |

Unknown keys in `game { ... }` fail at compile time so typos are caught immediately.

---

## 4. Type System & Game Primitives

### Scalar Primitives

| Type | C99 Mapping | Size | Description |
| :--- | :--- | :--- | :--- |
| `int` | `int32_t` | 4 B | Signed 32-bit integer |
| `u8` | `uint8_t` | 1 B | Unsigned 8-bit integer |
| `u16` | `uint16_t` | 2 B | Unsigned 16-bit integer |
| `u32` | `uint32_t` | 4 B | Unsigned 32-bit integer |
| `f32` | `float` | 4 B | 32-bit single-precision float (PSP hardware FPU) |
| `bool` | `bool` | 1 B | `true` or `false` |
| `void` | `void` | 0 B | No return value |

### Vectors & Rectangles (`vec2`, `vec3`, `rect`)

Brace literals `{ ... }` infer their type from the number of components and are 16-byte aligned in C99 for PSP VFPU compatibility:

```pspscript
var pos: vec2 = { 240.0, 136.0 }         // 2 components -> vec2 (.x, .y)
var dir: vec3 = { 0.0, 1.0, 0.0 }        // 3 components -> vec3 (.x, .y, .z)
var box: rect = { 20.0, 40.0, 10.0, 56.0 } // 4 components -> rect (.x, .y, .w, .h)

// Vector arithmetic & scalar scaling
var vel: vec2 = { 120.0, -40.0 }
pos += vel * dt
var offset: vec2 = pos - { 240.0, 136.0 }

// Built-in vector methods
var dist: f32 = offset.length()
var unit: vec2 = offset.normalized()
var alignment: f32 = unit.dot({ 1.0, 0.0 })

// Built-in rect methods & read-only center property
var other_box: rect = { 24.0, 44.0, 16.0, 16.0 }
var hit: bool = box.overlaps(other_box)
var inside: bool = box.contains(pos)
var mid: vec2 = box.center               // Read-only computed property ({ x + w * 0.5, y + h * 0.5 })
```

### Native PSP Colors (`color`)

Hex color literals (`#RRGGBB` or `#RRGGBBAA`) are packed at compile time into native PSP **ABGR8888** (`0xAABBGGRR`) `uint32_t` values—zero runtime byte-swapping required:

```pspscript
var cyan: color = #00E5FF        // Alpha defaults to 0xFF -> 0xFFFFE500u
var ghost: color = #FFFFFF80     // 50% translucent white  -> 0x80FFFFFFu

var red_channel: u8 = cyan.r     // Unpack channels with .r, .g, .b, .a
```

### First-Class Timers (`timer`)

Timers replace repetitive manual countdown boilerplate. Any `timer` field declared on an `actor` or `state` is **automatically ticked every frame** before `update(dt)` runs:

```pspscript
actor Turret {
    cooldown: timer = 0.5s       // Accepts 's' (seconds) or 'ms' (milliseconds)

    update(dt: f32) {
        if cooldown.elapsed() {
            // Fire projectile...
            cooldown = 750ms     // Restart timer to 0.75 seconds
        }
    }
}
```

Timers also expose `.remaining`, `.duration`, `.elapsed()`, `.ready()`, and `.reset()`.

### Fixed-Capacity Static Arrays (`[N]T`)

Dynamic arrays do not exist in PSPScript. All arrays have a compile-time constant length:

```pspscript
var scores: [8]int
var targets: [4]ref<Enemy>
var count: int = targets.len     // Evaluates to constant 4
```

### Generational Actor Handles (`ref<ActorName>`)

References to actors use `ref<ActorName>` (and can be set to `null`). Even if the referenced actor is destroyed and its pool slot is reused by a new actor, the generation counter mismatches and stale accesses fail safely instead of corrupting memory.

```pspscript
var locked_target: ref<Enemy> = null
if locked_target != null {
    send(locked_target, Hit { amount: 10 })
}
```

---

## 5. Variables & Static Memory Scopes

PSPScript makes memory lifetime explicit through four variable scopes:

| Syntax | Scope | Backing Storage | Lifetime |
| :--- | :--- | :--- | :--- |
| `global var x: int = 0` | `Global` | Static `.bss` | Entire application lifetime |
| `level var score: int = 0` | `LevelArena` | Static `.bss` / Level reset | Automatically reset to initial value on `goto` state transition |
| `var speed: f32 = 10.0` | `Stack` | C function stack | Current block/function |
| `temp var v: vec2 = { 1.0, 2.0 }` | `FrameArena` | `g_frame_arena` | Wiped automatically in $O(1)$ at the end of every frame |

```pspscript
global var high_score: int = 0       // Survives across 'goto GameOver' -> 'goto Match'
level var current_score: int = 0     // Resets to 0 whenever 'goto' changes state

fn compute_impulse(dt: f32) -> vec2 {
    temp var scratch: vec2 = { 50.0, -25.0 }  // Allocated from g_frame_arena
    var scaled: vec2 = scratch * dt           // Stack local
    return scaled
}
```

Type annotations are optional when an initializer is provided (`var speed = 120.0` infers `f32`; `var count = 5` infers `int`).

---

## 6. Structs & Compile-Time Assets

### Passive Value Structs (`struct`)

Structs group plain data values (with optional default field values). Recursive value cycles (a struct containing itself) are rejected at compile time.

```pspscript
struct Stats {
    score: int = 0,
    lives: u8 = 3,
    shield: f32 = 100.0
}
```

### Enumerated Types (`enum`)

Enums define nominal, type-safe sets of named variants (4 bytes / `int32_t` in C99). Different enum types and `int` cannot be mixed implicitly, and uninitialized enum variables default to their first variant (`0`):

```pspscript
enum Season {
    Spring,
    Summer,
    Fall,
    Winter
}

global var current_season: Season = Season.Spring
```

### Compile-Time Constants (`const`)

Declare immutable, zero-RAM constants at **top-level** or **local** scope with `const NAME[: type] = expr`. Constant expressions are evaluated at compile time and can be used in expressions, fixed array sizes (`[N]T`), actor pool capacities (`actor Enemy[N]`), and `match` patterns:

```pspscript
const MAX_ENEMIES = 16
const MAP_W = 20
const MAP_H = 12
const GRAVITY: f32 = 420.0
const HUD_GOLD = #FFF275

actor Enemy[MAX_ENEMIES] {
    pos: vec2 = { 0.0, 0.0 }
}

state Play {
    tiles: [MAP_W * MAP_H]u8

    update(dt: f32) {
        const HALF_G = GRAVITY * 0.5
        match button_code {
            BTN_UP => ...,
            _ => {}
        }
    }
}
```

### Compile-Time Assets (`asset`)

Assets declare PNG textures or spritesheets that are decoded at **compile time** by `AssetBaker.cs` and embedded directly into static C99 pixel arrays—requiring zero runtime file I/O or heap allocation on PSP:

```pspscript
// Full 32-bit color (ABGR8888) — ideal for crisp pixel art & spritesheets
asset hero_sheet = texture("../assets/Characters/Basic Charakter Spritesheet.png", format: ABGR8888)

// 16-bit color (RGBA4444) — half the VRAM footprint on PSP
asset house_tex = texture("../assets/Objects/Free_Chicken_House.png", format: RGBA4444)
```

Paths are resolved relative to the entry `.psps` file's directory, and uploaded to VRAM automatically at startup with their exact image `(width, height)`.

---

## 7. Actors: Singletons & Static Pools

Actors are the core game entities in PSPScript. An actor can be either a **singleton** (exactly 1 instance) or a **static pool** (up to `N` concurrent instances):

```pspscript
// Singleton actor (no [N] capacity)
actor Player {
    pos: vec2 = { 240.0, 136.0 }
    hp: int = 100

    init() {
        pos = { 240.0, 136.0 }
    }

    update(dt: f32) {
        if button_held(16) { pos.y -= 180.0 * dt }
        if button_held(32) { pos.y += 180.0 * dt }
    }

    draw() {
        draw_rect({ pos.x, pos.y, 16.0, 16.0 }, #00E5FF)
    }
}

// Pooled actor (static pool of up to 32 active instances)
actor Bullet[32] {
    pos: vec2
    vel: vec2 = { 300.0, 0.0 }
    life: timer = 1.5s

    update(dt: f32) {
        pos += vel * dt
        if life.elapsed() {
            destroy self
        }
    }

    draw() {
        draw_rect({ pos.x, pos.y, 4.0, 4.0 }, #FFF275)
    }
}
```

### Lifecycle Hooks

Both `actor` and `state` blocks support four optional lifecycle hooks:
- `init()` — Runs when the actor is spawned (or when entering the state).
- `update(dt: f32)` — Runs once per frame during Phase 1 (`dt` is frame delta time in seconds).
- `draw()` — Runs once per frame during Phase 3 (between `psps_video_begin_frame` and `psps_video_end_frame`).
- `exit()` — Runs right before the actor is destroyed (or before leaving a state).

### Spawning, Destroying & Iterating Over Pools

```pspscript
// Spawn with field overrides (returns ref<Bullet>)
var b = spawn Bullet { pos: { 40.0, 120.0 }, vel: { 320.0, 0.0 } }

// Or spawn without storing the handle
spawn Bullet { pos: { 40.0, 140.0 } }

// Safe iteration over all active instances in a pooled actor
each bullet in Bullet {
    if bullet.pos.x > 480.0 {
        destroy bullet
    }
}
```

> **Compile-time safety:** Attempting `each p in Player` on a **singleton** actor (declared without `[N]`) or using `self` outside an `actor` is caught by `SemanticAnalyzer` at compile time.

---

## 8. Typed Message Passing (`message`, `on`, `send`)

Actors communicate asynchronously via typed messages queued in a static frame mailbox and delivered in Phase 2 of every frame:

```pspscript
message Hit {
    amount: int,
    knockback: vec2
}

actor Enemy[32] {
    pos: vec2
    hp: int = 100

    on Hit(msg) {
        hp -= msg.amount
        pos += msg.knockback
        if hp <= 0 {
            destroy self
        }
    }
}
```

Sending a message to an actor handle:

```pspscript
send(target, Hit { amount: 25, knockback: { 12.0, 0.0 } })
```

At compile time, PSPScript verifies that:
1. `target` resolves to `ref<ActorName>`.
2. `ActorName` actually declares an `on Hit(...)` handler.
3. All required fields of `Hit` are provided with matching types.

At runtime, if `target` was destroyed before Phase 2 delivery, the generational handle check discards the message cleanly with zero crash risk.

---

## 9. Game States & Transitions (`state`, `goto`)

Game scenes (title screen, gameplay match, game over) are modeled as `state` blocks. The **first** `state` declared in the file is entered automatically at startup.

```pspscript
state Gameplay {
    init() {
        spawn Enemy { pos: { 360.0, 100.0 } }
    }

    update(dt: f32) {
        if current_score >= 500 {
            goto Victory
        }
    }

    draw() {
        clear_screen(#0B1021)
    }

    exit() {
        each e in Enemy {
            destroy e
        }
    }
}

state Victory {
    restart_delay: timer = 2.0s

    update(dt: f32) {
        if restart_delay.elapsed() {
            goto Gameplay
        }
    }

    draw() {
        clear_screen(#001122)
    }
}
```

When `goto NextState` executes:
1. The transition is queued for Phase 4 (end of the current frame).
2. The outgoing state's `exit()` hook runs.
3. `g_level_arena` and all `level var` globals are automatically reset.
4. The incoming state's fields are re-initialized and its `init()` hook runs.

---

## 10. Control Flow & Functions

PSPScript supports familiar, semicolon-free control flow and typed functions:

```pspscript
fn draw_dashed_net() {
    for i in 0..12 {
        draw_rect({ 239.0, 20.0 + (i * 20), 2.0, 10.0 }, #263859)
    }
}

fn sum_scores(scores: [8]int) -> int {
    var total: int = 0
    for i in 0..scores.len {
        total += scores[i]
    }
    return total
}

fn wait_until_edge(x: f32) -> f32 {
    for x < 250.0 {
        x += 20.0
    }
    return x
}
```

- `if condition { ... } else if other { ... } else { ... }`
- `condition ? expr_if_true : expr_if_false` — right-associative ternary conditional expression (also supported in compile-time `const` expressions)
- `match value { P1 | P2 => stmt_or_block, _ => ... }` — exhaustive pattern matching over `enum` or integer types (lowers to C99 `switch`), supporting `|` multi-patterns, `const` patterns, and **expression form** (`var speed = match diff { 0 => 120.0, 1 | 2 => 180.0, _ => 240.0 }`).
- **Field type inference & typed game constructors:** Fields in `actor`, `state`, `struct`, and `message` can omit `: Type` when given an initializer (`frame = 0`, `walking = false`, `anim_timer = 180ms`, `pos = vec2(240.0, 136.0)`). Typed constructors `vec2(x, y)`, `vec3(x, y, z)`, and `rect(x, y, w, h)` work in both runtime expressions and `const` declarations alongside `{ ... }` literals.
- `for condition { ... }` — Go-style conditional loop (`condition` must be `bool`)
- `for i in start..end { ... }` / `for i in start..=end { ... }` — exclusive (`..`) and inclusive (`..=`) integer range loops (`i` is an immutable, block-scoped `int`)
- `each item in PoolName { ... }` — safe active-slot iteration over actor pools
- `break` / `continue` — exits or skips to the next iteration of the innermost `for` or `each` loop immediately
- `return` or `return expr` (non-void functions must return a value on all code paths)
- **Bitwise operators (integers only):** `&`, `|`, `^`, `<<`, `>>`, unary `~`, and compound assignments `&=`, `|=`, `^=`, `<<=`, `>>=` (follows standard C99 precedence; useful for combining PSP button bitmasks like `BTN_CROSS | BTN_START` or flag fields).
- Functions without `-> Type` default to `void`.

```pspscript
fn season_speed(s: Season) -> f32 {
    match s {
        Season.Spring => return 1.0,
        Season.Summer => {
            return 1.2
        },
        Season.Fall => return 0.9,
        Season.Winter => return 0.6
    }
}
```

### First-Class Function Types & Zero-Heap Lambdas

PSPScript supports **function types** (`fn(T1, T2) -> R` or `fn()` shorthand for `fn() -> void`) and **non-capturing arrow lambdas** that compile directly to static 4-byte C99 function pointers with zero heap allocation:

```pspscript
actor Button[4] {
    on_click: fn() -> void = null

    on ButtonPress(msg) {
        // Calling a void function pointer is null-safe on PSP hardware
        on_click()
    }
}

fn apply_curve(t: f32, ease: fn(f32) -> f32) -> f32 {
    return ease(t)
}

fn linear(x: f32) -> f32 {
    return x
}

state MainMenu {
    init() {
        // Single-statement and block lambdas
        spawn Button { on_click: () => goto Match }
        spawn Button {
            on_click: () => {
                player_wins = 0
                save_game()
            }
        }

        // Contextual parameter type inference & named functions as values
        var eased = apply_curve(0.5, (t) => t * t)
        var same  = apply_curve(0.5, linear)
    }
}
```

- **Zero-heap non-capturing**: Lambdas cannot capture enclosing local variables or `self` (attempting to do so produces a clear compile-time error). They can freely access their own parameters, `const` values, `global`/`level` variables, `asset` handles, singleton actors, and `goto` transitions.
- **Null-safe `void` callbacks**: Function-typed fields and variables accept `null` and support `== null` / `!= null`. Calling a `void`-returning function pointer automatically guards against `NULL` in C99 so an unset callback never crashes PSP hardware.

---

## 11. Built-In PSP Runtime Functions, Input & Standard Library

### Rendering, Camera & Persistence (480×272 Logical Coordinates)

| Function | Signature | Description |
| :--- | :--- | :--- |
| `clear_screen` | `(color) -> void` | Clears the screen with an ABGR8888 color |
| `draw_rect` | `(rect, color) -> void` | Draws a filled rectangle |
| `sprite` | `(asset, vec2[, color]) -> void` | Draws a baked texture at `pos` with optional tint |
| `draw_subsprite` | `(asset, rect, vec2[, color][, bool[, bool]]) -> void` | Draws a sub-rectangle (`src_rect`) from a spritesheet at `pos`, with optional `tint`, `flip_x`, and `flip_y` |
| `draw_tilemap` | `(asset, [N]u8, int, int, int[, vec2]) -> void` | Draws a culled tilemap grid (`cols`, `rows`, `tile_size`, optional `origin`) |
| `set_camera` | `(vec2) -> void` | Sets the 2D world camera offset (`camera_pos`) |
| `get_camera` | `() -> vec2` | Returns the current 2D camera offset |
| `set_camera_enabled` | `(bool) -> void` | Enables (`true`) or disables (`false`, screen-space HUD) camera offsets |
| `draw_text` | `(string, vec2[, color[, int]]) -> void` | Draws bitmap text (supports `\n` and integer `scale`) |
| `draw_text_bytes` | `([N]u8, int, vec2, color[, int]) -> void` | Draws NUL-terminated text starting at byte `offset` in a `[N]u8` buffer |
| `set_bitmap_font` | `([1520]u8, [1520]u8, [95]u8) -> void` | Installs a custom 2-plane (foreground + drop-shadow) proportional 8×16 bitmap font |
| `draw_number` | `(int, vec2[, color[, int]]) -> void` | Draws an integer using the active bitmap font |
| `dyn_texture_init` | `(int, int, int) -> bool` | Allocates streaming `ABGR8888` texture slot (`0..7`) with `(width, height)` |
| `dyn_texture_upload` | `(int, [N]u32, int) -> void` | Uploads an `ABGR8888` pixel array into dynamic texture `slot` |
| `dyn_texture_draw` | `(int, rect, rect) -> void` | Draws `src` rectangle of dynamic texture `slot` to `dst` rectangle (camera-aware) |
| `save_game` | `() -> bool` | Saves all `global var` fields to Memory Stick (`sceUtilitySavedata`) / desktop file |
| `load_game` | `() -> bool` | Loads and verifies checksummed `global var` save data |

### Binary File I/O (`Runtime/psps_io.h`, 8 Static Slots)

| Function | Signature | Description |
| :--- | :--- | :--- |
| `file_open` | `(int, string) -> bool` | Opens a binary file for streaming reads in slot `0..7` (relative to `EBOOT.PBP` on PSP) |
| `file_read` | `(int, int, [N]u8, int) -> int` | Reads `length` bytes at `offset` from open `slot` into `dst`; returns bytes read |
| `file_read_all` | `(string, [N]u8, int) -> int` | Reads up to `max_len` bytes from `path` into `dst`; returns bytes read (or `-1`) |
| `file_write` | `(string, [N]u8, int) -> bool` | Writes `length` bytes from `src` to `path` (creates parent directory if needed) |

### Audio & Raw 8-bit PCM (`Runtime/psps_audio.h`)

| Function | Signature | Description |
| :--- | :--- | :--- |
| `play_sound` | `(asset<sound>[, f32]) -> void` | Plays a baked WAV sound effect on the 8-channel SFX mixer |
| `play_music` | `(asset<music>[, f32]) -> void` | Plays a looping baked WAV music track |
| `stop_music` | `() -> void` | Stops the currently playing BGM track |
| `play_pcm_s8` | `([N]u8, int, int, f32) -> void` | Plays a raw signed 8-bit PCM sound effect (`frame_count`, `rate_div`, `volume`) |
| `play_pcm_music_s8` | `([N]u8, int, int, f32) -> void` | Plays looping raw signed 8-bit PCM music from a static buffer |
| `set_master_volume` | `(f32) -> void` | Sets global mixer volume (`0.0..1.0`) |
| `stop_all_sounds` | `() -> void` | Silences all active SFX and music channels |

### Input

| Function | Signature | Description |
| :--- | :--- | :--- |
| `button_held` | `(int) -> bool` | `true` every frame the button bitmask is held down |
| `button_pressed` | `(int) -> bool` | `true` only on the frame the button transitions from up to down |

PSP button bitmasks (matching `Runtime/psps_input.h`):

| Button | Bitmask | Desktop Keyboard Fallback |
| :--- | :--- | :--- |
| `CROSS` | `1` | `Z`, `J`, `Space` |
| `CIRCLE` | `2` | `X`, `K` |
| `SQUARE` | `4` | `A`, `U` |
| `TRIANGLE` | `8` | `S`, `I` |
| `UP` / `DOWN` / `LEFT` / `RIGHT` | `16` / `32` / `64` / `128` | Arrow keys |
| `L` / `R` | `256` / `512` | `Q` / `W`, `E` |
| `START` / `SELECT` | `1024` / `2048` | `Enter` / `Backspace` |

### Single-Precision Math Intrinsics

`sin(x)`, `cos(x)`, `sqrt(x)`, `abs(x)`, `floor(x) -> int`, `min(a, b)`, `max(a, b)`, `clamp(val, low, high)`, `lerp(a, b, t)`.

### Standard Library Modules (`StdLib/`)

PSPScript ships with zero-allocation standard library modules written in pure `f32` PSPScript, imported by bare name (`import input`, `import collision`, or quoted `import "collision"`):

#### `input` (`StdLib/input.psps`)

Provides all PSP button bitmask constants (`BTN_CROSS`, `BTN_CIRCLE`, `BTN_SQUARE`, `BTN_TRIANGLE`, `BTN_UP`, `BTN_DOWN`, `BTN_LEFT`, `BTN_RIGHT`, `BTN_L`, `BTN_R`, `BTN_START`, `BTN_SELECT`) and a D-Pad vector helper:

| Symbol | Type / Signature | Description |
| :--- | :--- | :--- |
| `BTN_*` | `const ...: int` | Compile-time PSP controller button bitmasks matching `Runtime/psps_input.h` (zero RAM, usable in `match`) |
| `dpad_vector` | `() -> vec2` | Returns unnormalized directional vector (`-1.0..1.0` per axis) from held D-Pad buttons |

```pspscript
import input

actor Player {
    pos: vec2 = { 216.0, 112.0 }
    speed: f32 = 140.0

    update(dt: f32) {
        temp var dir: vec2 = dpad_vector()
        if dir.length() > 0.0 {
            pos += dir.normalized() * speed * dt
        }
    }
}
```

#### `collision` (`StdLib/collision.psps`)

Value structs:
- `AABB { pos: vec2 = { 0.0, 0.0 }, size: vec2 = { 0.0, 0.0 } }`
- `Circle { center: vec2 = { 0.0, 0.0 }, radius: f32 = 0.0 }`

Pure collision queries (for built-in `rect` overlap/containment, use `r.overlaps(other)` and `r.contains(point)` directly):

| Function | Signature | Description |
| :--- | :--- | :--- |
| `aabb_overlaps` | `(a: AABB, b: AABB) -> bool` | Axis-aligned bounding box overlap test |
| `aabb_contains_point` | `(box: AABB, point: vec2) -> bool` | Inclusive point-in-AABB test |
| `circle_overlaps` | `(a: Circle, b: Circle) -> bool` | Squared-distance circle-circle overlap test |
| `circle_aabb_overlaps` | `(c: Circle, box: AABB) -> bool` | Closest-point circle-AABB overlap test |

```pspscript
import collision

state Arena {
    player_box: AABB
    hazard: Circle
    hit: bool = false

    init() {
        player_box.pos = { 100.0, 100.0 }
        player_box.size = { 24.0, 24.0 }
        hazard.center = { 120.0, 112.0 }
        hazard.radius = 10.0
    }

    update(dt: f32) {
        hit = circle_aabb_overlaps(hazard, player_box)
    }
}
```

---

## 12. 2D Camera, Tilemaps, Bitmap Fonts & Save Data

PSPScript includes built-in runtime support for scrolling worlds, spritesheets, HUD text, and Memory Stick save data without any dynamic heap allocation:

```pspscript
asset world_sheet = texture("tiles.png", format: RGBA4444)

// All 'global var' fields are packed into a contiguous PspsGlobalState_t struct
// that save_game() and load_game() serialize atomically with an FNV-1a checksum.
global var high_score: int = 0
global var world_tiles: [64]u8

state Overworld {
    init() {
        if !load_game() {
            high_score = 0
            save_game()
        }
        world_tiles[0] = 1
        set_camera({ 32.0, 16.0 })
    }

    draw() {
        clear_screen(#0B1021)

        // 1. World-space rendering (follows camera_pos with 480x272 frustum culling)
        set_camera_enabled(true)
        draw_tilemap(world_sheet, world_tiles, 8, 8, 16)
        draw_subsprite(world_sheet, { 0.0, 0.0, 16.0, 16.0 }, { 64.0, 48.0 })

        // 2. Screen-space HUD rendering (ignores camera_pos)
        set_camera_enabled(false)
        draw_text("HIGH SCORE:", { 8.0, 8.0 }, #FFFFFF, 2)
        draw_number(high_score, { 192.0, 8.0 }, #FFF275, 2)
    }
}
```

- **PSP Hardware (`__PSP__`)**: `save_game()` and `load_game()` invoke `sceUtilitySavedata` (`PSP_UTILITY_SAVEDATA_AUTOSAVE` / `AUTOLOAD`) to persist `DATA.BIN` under `ms0:/PSP/SAVEDATA/`.
- **Desktop Preview**: The same checksummed binary format is saved to `savedata/<GAME_ID>.bin` for local testing.

### Compile-Time Baked Tiled Tilemaps (`.tmx` / `.tmj`)

For full levels authored in [Tiled](https://www.mapeditor.org/), declare a `tilemap` asset. PSPScript bakes all visible tile layers (`uint16_t` cells with 14-bit global tile IDs + H/V flip flags), **multiple `<tileset>` / `.tsx` atlases** (resolved automatically by `firstgid`), and a compact collision grid (from a `"Collision"` layer and/or `<tile>` `solid = true` properties in any `.tsx`) directly into static C99 arrays at compile time:

```pspscript
// Share an explicit texture across multiple maps (saves PSP VRAM)
asset world_sheet = texture("tiles.png", format: ABGR8888)
asset level1 = tilemap("maps/level1.tmx", tileset: world_sheet)

// Or auto-bake one or more .tsx tileset PNGs from Tiled + enable runtime tile edits (auto-reset on 'goto')
asset farm = tilemap("maps/farm.tmj", mutable: true, collision_layer: "Collision")

// Single-layer solid terrain (automatically drawn if it's the only layer, or force with draw_collision: true)
asset stage = tilemap("maps/stage.tmx", collision_layer: "Terrain", draw_collision: true)

state Overworld {
    player_box: rect = { 32.0, 32.0, 14.0, 14.0 }

    update(dt: f32) {
        if !farm.collides_rect(player_box) {
            // Safe to move...
        }
        farm.set_tile(0, 2, 2, 5)
    }

    draw() {
        set_camera_enabled(true)
        farm.draw_layer(0)   // Ground layer
        // Draw actors here...
        farm.draw_layer(1)   // Foreground layer
    }
}
```

| Member | Signature / Type | Description |
| :--- | :--- | :--- |
| `.cols`, `.rows`, `.tile_size`, `.layer_count` | `int` (read-only) | Compile-time map dimensions |
| `.draw([origin])` | `void` | Draws all visible non-collision layers with 480×272 camera culling |
| `.draw_layer(layer[, origin])` | `void` | Draws a single layer (supports H/V tile flips) |
| `.get_tile(layer, col, row)` | `int` | Bounds-checked tile ID lookup (`0` = empty or out of bounds) |
| `.is_solid(col, row)` | `bool` | Bounds-checked collision grid lookup |
| `.collides_rect(hitbox)` | `bool` | Returns `true` if any tile overlapped by `hitbox: rect` is solid |
| `.set_tile(layer, col, row, id)` | `void` | Mutates tile cell at runtime (requires `mutable: true`) |
| `.set_solid(col, row, solid)` | `void` | Mutates collision cell at runtime (requires `mutable: true`) |
| `.reset()` | `void` | Restores writable `.bss` map from `.rodata` template (requires `mutable: true`; also runs automatically on `goto`) |

### Compile-Time Baked WAV Audio (`sound` & `music`)

PSPScript bakes uncompressed 8-bit/16-bit PCM `.wav` files directly into static `.rodata` `int16_t` arrays at compile time, mixed by a zero-heap 44.1 kHz SDL2 software mixer (`Runtime/psps_audio.h`, 8 concurrent SFX voices + 1 dedicated looping BGM channel):

```pspscript
asset bounce_sfx = sound("sfx/bounce.wav")             // Auto-normalized to mono 44.1 kHz
asset theme_bgm  = music("bgm/theme.wav", rate: 22050) // Preserves mono/stereo; 22.05 kHz halves RAM

state Match {
    init() {
        set_master_volume(0.85)
        theme_bgm.play(0.6)      // Loops seamlessly across 'goto' state transitions
    }

    update(dt: f32) {
        if button_pressed(BTN_CROSS) {
            bounce_sfx.play(0.9) // Or shorthand: play_sound(bounce_sfx, 0.9)
        }
    }
}
```

| API | Description |
| :--- | :--- |
| `sfx.play([volume])` / `play_sound(sfx[, volume])` | Plays a `sound` asset (default volume `1.0`); steals oldest voice if all 8 SFX slots are busy |
| `bgm.play([volume])` | Starts looping a `music` asset on the dedicated BGM channel |
| `bgm.stop()` / `bgm.pause()` / `bgm.resume()` | Stops, pauses, or resumes the active BGM track |
| `set_master_volume(vol: f32)` | Sets global mixer volume (`0.0..1.0`) |
| `stop_all_sounds()` | Immediately silences all 8 SFX voices |

### Spritesheet Animation (`draw_subsprite` + `timer`)

Combine `draw_subsprite` with an auto-ticking `timer` field for smooth frame-rate-independent animations:

```pspscript
actor Hero {
    pos: vec2 = { 216.0, 112.0 }
    dir_row: int = 0             // 0=Down, 1=Up, 2=Left, 3=Right
    frame: int = 0               // 0..3
    anim_timer: timer = 140ms

    update(dt: f32) {
        if anim_timer.elapsed() {
            frame += 1
            if frame >= 4 { frame = 0 }
            anim_timer = 140ms
        }
    }

    draw() {
        var src_x: f32 = frame * 48
        var src_y: f32 = dir_row * 48
        draw_subsprite(hero_sheet, { src_x, src_y, 48.0, 48.0 }, pos)
    }
}
```

### Binary File I/O, Streaming Dynamic Textures & Runtime PCM (v0.4)

For procedural visuals, external level/dialogue packs, or synthesized audio without heap allocation, combine static arrays with `psps_io.h`, `dyn_texture_*`, `draw_text_bytes`, and `play_pcm_s8`:

```pspscript
global var dyn_pixels: [4096]u32     // 64x64 ABGR8888 streaming pixel buffer
global var msg_buf: [64]u8           // Static byte buffer for binary file I/O
global var beep_pcm: [2048]u8        // Raw signed 8-bit PCM buffer

state Demo {
    init() {
        dyn_texture_init(0, 64, 64)
        file_write("savedata/hello.bin", msg_buf, 16)
        file_read_all("savedata/hello.bin", msg_buf, 64)
    }

    draw() {
        dyn_texture_upload(0, dyn_pixels, 64)
        dyn_texture_draw(0, { 0.0, 0.0, 64.0, 64.0 }, { 176.0, 72.0, 128.0, 128.0 })
        draw_text_bytes(msg_buf, 0, { 12.0, 240.0 }, #FFFFFF, 1)
    }
}
```

To replace the default 8×8 font with a custom proportional 8×16 font with drop shadows, call `set_bitmap_font(fg_rows, sh_rows, widths)` during `init()`.

---

## 13. The Deterministic 4-Phase Frame Loop

Every compiled PSPScript program executes the same predictable loop per frame:

```text
┌──────────────────────────────────────────────────────────┐
│ Phase 1: Input & Update                                  │
│   • Poll PSP controller / desktop keyboard               │
│   • Tick all timer fields on active state & actors       │
│   • Run update(dt) on active state & active actors       │
├──────────────────────────────────────────────────────────┤
│ Phase 2: Message Delivery                                │
│   • Drain static frame mailbox                           │
│   • Resolve generational handles & dispatch on Msg(...)  │
├──────────────────────────────────────────────────────────┤
│ Phase 3: Render (480×272)                                │
│   • Begin frame                                          │
│   • Run draw() on active state & active actors           │
│   • Present frame (VSync)                                │
├──────────────────────────────────────────────────────────┤
│ Phase 4: Frame Cleanup & State Transitions               │
│   • Reset g_frame_arena (wipes all 'temp var' data)      │
│   • Apply pending 'goto' transition & reset LevelArena   │
└──────────────────────────────────────────────────────────┘
```

---

## 14. Complete Playable Examples

Explore the modular PSPScript projects in `examples/`:

1. **[examples/pong/main.psps](../examples/pong/main.psps)** — Full Pong game with `import input`, built-in `rect.overlaps(...)` & `rect.center`, range `for i in 0..12`, message-driven `MainMenu` (`Button[4]`, `ButtonFocus`, `ButtonPress`), selectable CPU difficulty, `Ball[4]` pool, `PaddleBounce` messages, bitmap font HUD, and `save_game()` / `load_game()`.
2. **[examples/sprite/main.psps](../examples/sprite/main.psps)** — Static PNG sprite baking (`Free_Chicken_House.png`, `Egg_item.png`), `import input` + `dpad_vector()` with `temp var`, tint cycling via `CycleTint` message, and pooled bobbing `Egg[8]` actors.
3. **[examples/anim/main.psps](../examples/anim/main.psps)** — 4-directional spritesheet animation (`Basic Charakter Spritesheet.png`, `Free Chicken Sprites.png`) using `import input` + `dpad_vector()`, `draw_subsprite`, auto-ticking `timer` frame clocks, pooled `Chicken[6]` AI + `Startle` message, and 2D camera tracking.
4. **[examples/io_dyn/main.psps](../examples/io_dyn/main.psps)** — v0.4 showcase demonstrating streaming dynamic textures (`dyn_texture_init` / `dyn_texture_upload` / `dyn_texture_draw`), binary file I/O (`file_write` / `file_read_all`), byte-buffer text (`draw_text_bytes`), and runtime 8-bit PCM audio (`play_pcm_s8`).

```bash
# Build PSP EBOOT.PBP for any example
dotnet run -- examples/pong/main.psps
dotnet run -- examples/sprite/main.psps
dotnet run -- examples/anim/main.psps
dotnet run -- examples/io_dyn/main.psps

# Or compile & play on desktop Linux
dotnet run -- examples/io_dyn/main.psps --c-only --desktop && ./build/game_desktop
```
