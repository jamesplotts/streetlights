# Streetlights

[![License: MITNC-1.0](https://img.shields.io/badge/License-MITNC--1.0-red.svg)](https://github.com/the-shop/mitnc/blob/main/LICENSE)

A Railroader 0.6+ mod that lights up the towns and roads at night with period-authentic 1940s–50s gooseneck wooden utility streetlights on every street corner and reaching out over every railroad grade crossing.

![Gooseneck streetlights illuminating a railroad crossing and street at dusk](docs/streetlights.jpg)

## What It Does

- **Every street corner & intersection:** Automatically scans the map's road network (base map and modded roads) and places a wooden utility pole with a sweeping 2.4 m gooseneck mast arm at every intersection and sharp corner, clear of the pavement and tracks.
- **Above every railroad crossing:** Finds every road-over-rail grade crossing on the map and places a streetlight reaching out over the crossing (with a second pole on the opposite diagonal for wide multi-track crossings).
- **Visible glowing glass globe & bright ground pools:** Unlike deep-bowl hooded fixtures where the bulb is hidden under a cap, each streetlight uses a shallow radial-wave reflector with a large, exposed frosted teardrop glass globe hanging cleanly below the rim so the warm tungsten glow is visible from every angle — paired with a bright warm spotlight casting a clear pool of light across the intersection or crossing below.
- **Dusk-to-dawn schedule:** Uses Railroader's native `ClockDriver.ScheduleByLightLevel` so streetlights warm up naturally at dusk and turn off at dawn.
- **Performance-friendly:** All poles and glowing globes stay visible at long range across the valley, while a pooled set of Unity spotlights follows the camera to keep frame rates smooth and avoid URP per-object light limits.

## Controls & Settings

- **Ctrl+Shift+L:** Toggle streetlights on or off.
- **Company > Settings > Mods > Streetlights:** Adjust brightness, pool reach, active light pool count, pool distance, toggle street corners or railroad crossings independently, or enable *Always on (day & night)* to inspect placement in daylight. Settings are saved to `Streetlights.json` in the mod folder.

## Install

1. Enable **Preferences > Features > Experimental > Allow Unsafe DLL Mods** in Railroader.
2. Install with Switchyard, or unzip `Streetlights_<version>.zip` into `Documents/Railroader/Mods/`.
3. Enable **Streetlights** on the main menu's **Mods** screen.

## Changelog

### 0.1.1 (2026-12-29)
- Staggered dusk/dawn switching: each streetlight now switches on at dusk and off at dawn independently at a fresh random time within 3 in-game minutes instead of all switching at once.

### 0.1.0 (2026-12-28)
- Initial release: procedural 1940s–50s gooseneck utility streetlight pole with shallow radial-wave reflector and exposed teardrop glass globe, automatic placement at every street corner and railroad grade crossing, bright warm ground spotlights with camera-distance pooling, native dusk/dawn schedule, `Ctrl+Shift+L` toggle, and **Company > Settings > Mods > Streetlights** settings page.
