Beta 5 starts a session with the vehicle you choose, reads the timetable trip and the driver's camera, adds bridge protocol 3 for Runtime Modules, keeps Direct3D hooks working after a device reset and closes a security issue in session profiles. Updating from Beta 4 is recommended.

What is new in this release was tested offline only (automated suites, simulated memory and static analysis). It has **not** been validated in a real OMSI session yet and is **experimental**. See `docs/status/runtime-validation-status.md` for the evidence of each feature.

## Security

- **Session profiles.** YamlDotNet goes from 15.1.2 to 18.1.2 ([GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h)). In Beta 4 and earlier, a malicious `profile.yaml` could crash OmsiLaunch. Such a file, or one with excessive nesting, is now rejected with `OL_E_SESSION_PROFILE_INVALID`.

## Fixed

- **Direct3D hooks after a device reset.** The hooks of OmsiLaunch and of its modules could be lost when OMSI reset the Direct3D device, so a module stopped drawing and did not stop cleanly. They are now put back, and each time is reported as the `d3d.hooks.restored` event. A hook that belongs to another program is never overwritten.
- **Diagnostics flags.** `/log`, `/verbose`, `/trace-process` and `/omsi-logall` now do what they say.
- **Failure messages.** `OmsiLaunchW.exe` explains a failure in one sentence and one dialog.

## New, experimental (runtime validation pending)

- **Player vehicle at start.** `/new` creates the vehicle given by `/vehicle`, with `/repaint`, `/hof`, `/fleet` and `/registration`.
- **Driver's camera.** `camera driver get` and `camera driver set` read and adjust its position, angle and field of view.
- **Timetable trip.** `player trip get` reads the line, tour, trip, target, next stop and delay. `player trip stops list` lists the stops of the trip with their times.
- **OMSI language.** `language get` reads the interface language OMSI started with.
- **Removed objects.** The `entity.removed` event says when a vehicle or human that a client holds has left the world.
- **Runtime Modules bridge protocol 3.** Modules that declare protocol 3 need this release or later; protocols 1 and 2 are still served. It adds:
  - catalog operations run inside OMSI, a periodic tick and native execute;
  - the OMSI version and the location of community content;
  - keyboard and mouse capture for a module's own menu, and replacement of the pause menu;
  - auxiliary components tied to the session;
  - optional SHA-256 pins, with `/pack-module` and `/verify-module`;
  - a warning in the plan when another plugin or a local `d3d9.dll` uses a Direct3D function that a module hooks.

## Not available

Moving a vehicle across map tiles, taking over a vehicle that is already on the map and calendar writes. See `docs/reference/known-limitations.md`.

## Install

Extract `OmsiLaunch-0.1.0-beta5.zip` into the OMSI 2 folder. It needs the .NET 6 Desktop Runtime x64 and the .NET 6 Runtime x86.

The license remains LGPL-3.0-only.
