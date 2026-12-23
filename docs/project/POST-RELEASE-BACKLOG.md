# Post-Release Backlog

Status: NORMATIVE

The first Current release must not expose unsafe generic pointer/list mutation.
The following work is intentionally post-release unless an exact profile-bound
semantic operation closes before the release gate:

- A distinct D3D9 device-loss transition. Device status, texture
  create/update/query/release and device Reset (resetting/restored, generation
  advance, stale-handle rejection, a request during Reset) are runtime-proven
  (runtime closure `D01`); OMSI went straight to `DEVICENOTRESET`, so `lost`
  was not produced.
- Cross-tile/spatial/ODE vehicle rebind. Local transforms are not a correct
  teleport or an authority-replication primitive.
- High-frequency authoritative vehicle puppet control.
- Generic pointer/list writes and low-level ODE APIs.
- OmsiHook RPC compatibility mode.
- Legacy NT6 and XP ports, after `legacy-port-base` is frozen.

Items recorded by the beta3 hardening round:

- Making cooperative shutdown the default. It is implemented as an opt-in
  (`/cooperative-shutdown`, OMSI's own exit routine with a forced-termination
  fallback); the default changes only after runtime validation of the restore
  behaviour that follows it.
- Cross-logon installation lease. The named semaphore
  `Local\OmsiLaunch.Installation.<sha256(root)>` is per logon session; a
  second logon can start a competing owner. Accepted risk for beta3.
- Native-speaker editorial review of the localized documentation. The
  translations under `docs/localized/` are mechanically validated against the
  canonical English pages; editorial review may be done incrementally.
- Taking over a vehicle that is already on the map during a session. The player's
  vehicle is chosen at start; no safe native sequence is known for a later change.
