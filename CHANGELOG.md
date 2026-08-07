# Changelog

All notable changes to Task Item Indicator are documented here. Format follows [Keep a Changelog](https://keepachangelog.com/); versions follow [SemVer](https://semver.org/).

## [Unreleased]
### Added
- On-screen ring indicator when you are near a task item you still need, backporting the task item locator from live 1.0.5.0
- Directional arcs - the part of the ring facing the item brightens, so an item behind you lights the bottom
- The whole ring goes bright when you are close and looking at it, and drops back to directional if you turn away
- Ring is generated at runtime from measurements taken off BSG's reveal footage, no ripped assets
- Config for trigger distance, scan interval, ring scale, opacity, unlit level, direction sharpness, converge distance and fade behaviour
