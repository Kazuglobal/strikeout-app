# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Security

- **Never read `.env` / `.env.*` files** (or any local secrets file). Do not open, print, or echo their contents. If a value from them is needed, ask the user or reference the variable name only.

## What this project is

Interactive **projection-mapping "Strike-out" (ストラックアウト)** content for an experiential digital-content facility. Players throw balls at a 3×3 grid of targets projected on a wall; a 2D LiDAR detects hit positions and the projected image reacts in real time. It must run on the facility's **existing hardware only** and **coexist with the existing PJM system without affecting it** (this is a hard RFP requirement, not a preference).

The binding requirement is the RFP (仕様書); the supplied 提案書 (8 creative concepts) is reference material. Concept #1 (メジャーリーガー / ストライクゾーン) is this strike-out content; concept #2 (シャボン玉) is out of scope (needs a camera, not available). Concepts #3–#8 (恐竜/モンスター/隕石/火山/巨大ロボット等) are candidate art for the 5-target-mode's hidden illustrations.

## Current state (read before assuming a toolchain exists)

**Pre-implementation.** There is no application code, build system, or test harness yet — only spec docs. Do not invent build/lint/test commands; none exist until the Unity project is scaffolded. The authoritative design lives in `docs/`, authored via a multi-agent spec-planning workflow (draft → adversarial review → refine). **Read `docs/00_index.md` first**, then `docs/10_canonical_decisions.md`.

- **`docs/10_canonical_decisions.md` is the single source of truth and OVERRIDES the section docs (`01`–`08`) wherever they disagree.** The eight sections were refined in parallel and did *not* fully converge, so contested values are decided only in doc 10 — always trust doc 10. Notably: IPC OSC ports are **`9100/9101`** (sections `01`/`02`/`07` still say `9000/9001` — superseded); the `/hit` `HitEvent` schema is 9 args incl. `x_wall_mm/y_wall_mm`, no `playerId`, projection-pixel coords; Hard target size is **`0.70×`**; basic-mode throw count is **10**; cell debounce **150 ms**; letterbox projection (native 16:10).
- `docs/99_review_findings.md` is the audit trail of the 47 review findings (3 critical, 16 high).
- **Unresolved P0 items to settle before implementing** (see doc 10 §10.6/10.9/10.5): fast-ball capture is likely *physically infeasible* at ≥98% with a single 40 Hz LiDAR (may force a hardware change that conflicts with "existing equipment only"); the shared sensor's mounting plane may be incompatible with the light-curtain method and the "no impact" rule; and the projector may lack a low-latency mode. These need client agreement — do not code around them silently.

## Repository gotcha

The git repo root is **`C:/Users/s1598`** (the home directory), **not** this `strikeout/` folder. `git status`/`git add`/`git commit` from here operate on the whole home tree and will show unrelated projects (HP-test, Xbookmark, mapsefe, …). **Always scope git operations to `strikeout/`** (e.g. `git add strikeout/…`); never `git add -A` / `git add .` from a parent. Consider `git status -- strikeout` to see only this project's changes.

## Locked architecture (all implementation must follow — see docs for detail)

- **Hit detection = LiDAR "light-curtain".** The Hokuyo UST-10LX (2D LiDAR: 270°, 0.06–10 m, 0.25° step, 25 ms/40 Hz scan, ±40 mm, Ethernet/SCIP 2.0) is mounted so its scan plane is **parallel to and a few cm in front of the wall**. A ball crossing the plane returns points `(r, θ)` → wall `(x, y)` via a calibrated **homography** → projector pixel `(u, v)` → target-grid hit. Not a camera; unaffected by projection light and room lighting.
- **Engine = Unity (C#, URP), Windows standalone**, offline/DVD-installable, staff-operable (kiosk/attract loop).
- **Two decoupled processes.** (A) *Sensor service*: reads the LiDAR, does background subtraction → clustering → coordinate transform, emits hit events over **OSC/UDP on localhost**. (B) *Unity app*: consumes events, runs game/scoring/render/audio. A single-process native-plugin variant is the documented fallback.
- **Coexistence.** Do not modify existing PJM software. Projector (via HDbaseT) and the LiDAR (single-client TCP) are **time-shared** — assume only one content runs at a time (flagged 要確認). Document all IP/ports used; avoid conflicts; leave the existing environment untouched on start/stop.
- **Calibration** is an in-app wizard (≥4-point homography) persisted to a config file; projector geometry uses EPSON's built-in geometry correction plus optional in-app warp.
- **Latency target < 100 ms** hit→feedback. Balls are the **existing φ5 cm PVC balls** (design detection for these). Multiplayer = multiple clusters per scan (players are anonymous).

## The 5 game modes (RFP §4)

1. **基本** (1P) — hit count of all 9 targets within a pitch limit.
2. **難易度** (1P) — target size varies by difficulty.
3. **指定ターゲット** (1P) — accuracy at hitting the on-screen designated next target.
4. **タイムアタック** (1P) — score within a time limit.
5. **イラスト出現** (multiplayer) — ~5×5 targets; hits clear targets to reveal one of ~5 hidden background illustrations.

## Highest-risk item to de-risk first

Reliably detecting a **fast-moving 5 cm ball** with a 40 Hz scan (a ball at ~10 m/s moves ~25 cm per 25 ms scan, so it may appear in only 1–2 frames). Build the sensor-detection prototype and validate on-site early — it is the critical-path risk in the WBS.

## Conventions

Global user rules apply (see `~/.claude/rules/`): immutable data (no mutation), many small focused files (200–400 lines typical, 800 max), comprehensive error handling, zod-style input validation, no stray `console.log`, conventional-commit messages (`feat:`/`fix:`/…). Project docs and UI copy are **Japanese**; keep that language for user-facing text, the operation manual (納品物), and spec updates.
