# Player Vehicle

Status: IMPLEMENTED, RUNTIME VALIDATION REQUIRED

`PlayerVehicleSpec` uses canonical vehicle `.bus`, repaint and HOF identities,
plus a fleet number and a registration. It applies to NEW_MAP sessions only: a
saved situation or a last state brings its own player vehicle, so a request
with either makes the plan not runnable.

## Planning

`PlayerVehicleResolver` resolves the request against the installation. `Model`
is required by every other field. OMSI compares a repaint and a HOF by name, so
the installed identities become the names their files declare. The HOF must be
in the vehicle's own folder; a HOF that the session itself installs there
counts, and one it removes does not. The fleet number and the registration are
limited to 64 characters on one line. The result travels in the startup handoff
(wire version 9).

## Creation

The plugin creates the vehicle a few UI ticks after the world starts, before it
reports `gameplay.entered`, following the sequence of OMSI's own vehicle dialog:
the vehicle is made at the selected entrypoint, finished, moved to the main list
and made the player's. `world.player-vehicle.creating` and
`world.player-vehicle.created` report it. If OMSI does not create it, the session
fails with `OL_E_PLAYER_VEHICLE_APPLY_FAILED` and the files are restored.

The native targets are resolved per capability (`player-vehicle.create`). On a
build where they cannot be verified, the start is refused before any hook.

## During a session

`player-vehicle.take-over` gives the player a vehicle that is already on the map,
through the state changes of OMSI's own "search for bus" list: every coupled part
leaves AI control, the vehicle becomes the player's and the view goes to its
outside camera. Only vehicles OMSI would list are accepted.

`player-vehicle.move` places the player's vehicle at an entrypoint of the map, on
any tile, through OMSI's own position dialog, which is never shown. An occupied
entrypoint is not offered. There is no move to free coordinates.

OMSI allows neither while the player drives a timetable trip; the operations are
refused then. Both await runtime validation. `road-vehicles.spawn` still creates
AI vehicles only.
