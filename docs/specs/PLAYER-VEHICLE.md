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

## Not offered

Taking over a vehicle that is already on the map has no known safe native
sequence (`player.assign-headless`). `road-vehicles.spawn` creates AI vehicles
only.
