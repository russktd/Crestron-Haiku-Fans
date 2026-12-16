# Big Ass Fans Haiku (SenseME) Control for Crestron

Two-way local IP control and real-time feedback module for Big Ass Fans Haiku (SenseME) ceiling fans on Crestron control processors, built with SIMPL# and SIMPL+.

## Features
- **Local Network Control:** Direct LAN communication using the Haiku SenseME protocol—no cloud account required.
- **Fan Control & Feedback:** Power, discrete speed levels, airflow direction, and Whoosh mode control with live state feedback.
- **Integrated Light Control:** Dimming level, on/off control, and color temperature adjustment (on supported fixtures) with real-time feedback.
- **SIMPL# Reliability:** Handles UDP/JSON command formatting, timing, and state parsing cleanly in C# to avoid timing issues in pure SIMPL+.

## Repository Structure
- `src/` — SIMPL# C# library source code and Visual Studio solution/project files.
- `simpl/` — SIMPL+ wrapper module (`.usp`), demo/test program (`.smw`), and precompiled `.zip` distribution package.
- `docs/` — Module signal/parameter reference and build instructions.

## Installation
1. Download the archive from the `simpl/` directory (or the [**Releases**](../../releases) tab).
2. Extract the `.clz` and `.usp` files into your SIMPL Windows project directory (or your `Usrsplus` folder).
3. Add the Haiku module to your SIMPL Windows program, configure the fan's static IP address (or discovery parameters), and connect your fan/light signals.
4. See `docs/` or the module F1 help (`#HELP_BEGIN`) for full parameter, input, and output signal documentation.

## Disclaimer
Tested against SenseME-compatible Haiku hardware. Provided as-is without warranty—please test thoroughly on your target system and **use at your own risk**.

## License
Distributed under the MIT License. See `LICENSE` for details.
