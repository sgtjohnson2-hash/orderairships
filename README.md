# Order Airships

Hot-air balloons, airships and a homebuilt biplane for [Vintage Story](https://www.vintagestory.at).
Wood, doped linen, rope and fire. Everything is built on site and flown for real, by players or by NPC crews.

Mod ID: `orderairships` · Game version: 1.22.7

Order Airships is a fork of **Flying Machine** by **Eirik** (MIT). The biplane, its building site, fuel,
instruments, sounds and test suite are Eirik's work and are kept here. The mod ID, asset domain and project
were renamed so it can run beside the original.

## Lighter-than-air craft (new in Order Airships)

| Craft | Seats | Propulsion | Notes |
|---|---|---|---|
| Tethered observation balloon | 2 | none | On a 32-block rope: a lookout post that goes up and comes back down |
| Free balloon | 3 + cargo hook | none | Drifts with the wind (always east in VS, stronger higher up) |
| Airship | 4 + cargo hold | 2 propellers | Steers and flies against the wind |
| War airship | 8 + 2 cargo holds | 4 propellers | Three burners; built for an army |

- **Heat, not wings.** A burner fed with charcoal, coal, coke or firewood heats the envelope. Heat follows the
  burner slowly, so a pilot has to think ahead. Hold Ctrl with the burner shut to vent.
- **Real load.** Every passenger (80 kg) and every filled cargo slot counts. Lift falls off with height, so a
  heavy craft has a lower ceiling. Overloaded, it won't leave the ground.
- **Built on site** from a launch yard frame, in stages (basket or hull, burners, keel, rigging, envelope, tail,
  engines, seats). Airship engines and propellers are the flying machine's.
- **Mooring masts.** Right-click a mast to moor the nearest craft within 10 blocks; it holds still and the crew
  can step off at any height. Elsewhere you can only get out near the ground.
- **Pilot panel** on the right of the screen: burner, envelope heat, lift against load, fuel, height and climb.
- **Taken apart with a wrench** for all materials back, as with the plane.

### For modders and NPC crews

- `AirshipAutopilot.Steer(ship, seat.Controls, target, cruiseY)` presses the pilot seat's keys for one tick,
  exactly as a player would. It climbs, flies to the target and lets the envelope cool to land. It needs fuel
  like anyone else.
- The `orderairships-pilot` AI task does this for any NPC in a pilot seat that has a destination
  (`AirshipAutopilot.SetDestination(npc, target, cruiseY)`).
- `ship.TryAddFuel(slot, n)`, `ship.TryMoor(mastPos)`, `ship.Unmoor()`, `ship.LoadKg`, `ship.HeatToHover`.
- Vanilla physics freezes a vehicle on the server while its controlling seat is taken (the player's client moves
  it). With an NPC at the controls there is no client, so Order Airships lets the server move it
  (`NpcPilotPhysics`). This applies to the biplane too.

### Known limits

- Vintage Story's wind always blows along +X (east), so a free balloon can only drift east. Choose your height
  to choose your speed.
- The envelope does not collide with blocks; only the basket or gondola does. Mind the trees.
- Airship engines draw on the burner's solid fuel rather than Aqua Vitae.
- No burner sound yet. Balloon models are blocky by design and use vanilla textures.

---

## The flying machine (from the original mod)

A homebuilt biplane for [Vintage Story](https://www.vintagestory.at). Wood, linen and a
hammered-iron engine. It flies, mostly.

## Features

- **Built, not crafted.** Wings, engine, propeller, wheels and an instrument panel are
  made at the workbench and the anvil, then assembled step by step on a building site
  out in the open (9×9 blocks of flat ground).
- **Runs on Aqua Vitae.** Pour it into the tank with a bucket, jug or bottle. When the
  tank runs dry the engine dies and you glide.
- **Simple flight model.** Throttle and nose stay where you leave them, it stalls when
  too slow, and it needs a runway to take off.
- **Instruments.** Speed, altitude, fuel, compass, variometer and warning lamps.
- **Passenger seat and cargo shelf** for a chest, basket or crate.
- **Take it apart with a wrench** and get back every part it was built from, then
  rebuild it somewhere else.
- **Multiplayer-aware.** Only the builder (or admins / claim holders) can take it apart,
  one player fills the tank at a time, and you can't jump out mid-flight.

The in-game handbook has a full guide (search for "Flying Machine").

## Building from source

Requires the .NET 10 SDK and a Vintage Story install. The build looks for the game in
`%APPDATA%\Vintagestory`; set the `VINTAGE_STORY` environment variable if yours is elsewhere.

```sh
./build.sh      # packages a release zip into Releases/
./deploy.sh     # builds and copies the mod into your VintagestoryData/Mods folder
```

`tools/` holds the Node scripts that generate the model, item shapes and gauge textures.

## Testing

```sh
VINTAGE_STORY=~/path/to/vintagestory ./test.sh
```

This runs two checks:

- `node tools/check_generated.js` runs the generators in a temporary copy and fails if the
  committed shapes or textures differ from what they produce.
- `dotnet test tests/OrderAirships.Tests` runs [Atlas](https://github.com/Pixnop/Atlas)
  scenarios. Atlas boots a headless Vintage Story server in-process with the mod loaded.
  The scenarios cover registration, recipes, lang, fuel and refuelling, the building
  site's ground check, ownership, and build materials.

Extra arguments go to `dotnet test`, for example
`./test.sh --filter "FullyQualifiedName~PlaneScenarios"`. CI (`.github/workflows/ci.yml`)
runs both checks against the 1.22.7 dedicated server and uploads the packaged zip.

## License

Code and assets are under the [MIT License](LICENSE): do what you like with them, just
keep the license notice. The engine sounds are CC0, see [CREDITS](CREDITS.md).
