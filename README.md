# RendezvousPlot

A KSP 1.12.5 mod that visualizes orbital rendezvous in the target vessel's
LVLH (Local Vertical, Local Horizontal) frame.

- **Altitude vs Along-track** — radial separation vs in-track arc length
- **Top-Down (Cross-track vs Along-track)** — out-of-plane separation

The target sits at the origin (yellow `+`), the chaser's current position is a
white dot, the blue trail is the propagated path in the target's rotating
frame, planned-maneuver paths are dashed green continuing from a magenta
diamond at the burn point, and the rotating-frame relative velocity is
displayed in m/s.

## Frame

The target's RSW/Hill frame:

- `x̂` = radial outward from the primary body
- `ẑ` = orbital angular momentum direction (out of plane)
- `ŷ` = `ẑ × x̂` (along-track, in direction of motion)

Position outputs:

- Altitude = projection in the orbital plane minus the target radius
- Along = signed atan2 angle × target radius (wraps cleanly at ±π·r_target)
- Cross = component along ẑ

Relative velocity outputs (observed in the rotating frame):

- Rate, in m/s, along each LVLH axis
- `v_rel_rot = (v_c − v_t) − ω × (r_c − r_t)`, with `ω = (r_t × v_t) / |r_t|²`

So positive *along rate* means the chaser is gaining on the target prograde;
negative means closing along V-bar. Same intuition you'd use in a docking
camera HUD.

## Maneuver predictions

If the active vessel has maneuver nodes, the path after each burn is dashed
green; each transition is marked with a magenta diamond. If a maneuver kicks
the chaser into a different SOI from the target, the trail stops there.

## Eclipse marking

Segments of the trajectory where the chaser is in the parent body's shadow
(cylindrical umbra approximation) are drawn in a darker, cooler-toned version
of the trail color — so current-orbit shadowed segments are dim blue, and
post-maneuver shadowed segments are dim green dashed. The readout shows
`[in shadow]` when the chaser is currently eclipsed.

Caveats: the shadow check is a sharp cylinder (no penumbra, no atmospheric
extinction), and only the immediate parent body casts a shadow — a vessel
orbiting the Mun won't be detected as eclipsed by Kerbin.

## Manual vs. auto scaling

By default the plot auto-scales to fit the propagated trajectory. Toggle
**Manual scale** to enter `±range` values in km for each axis — useful for
close-in work where you want a fixed zoom level regardless of how far the
trajectory extends.

## Dependencies

- **ClickThroughBlocker** (`000_ClickThroughBlocker` in GameData) — required.
  Available on CKAN and SpaceDock.

## Build

You need:

- .NET SDK 6+ (or Visual Studio with the .NET Framework 4.8 targeting pack)
- A KSP 1.12.5 install with ClickThroughBlocker installed in GameData

Set `<KSPDir>` in `RendezvousPlot.csproj`, or pass on the command line:

```sh
# Windows
dotnet build -c Release -p:KSPDir="C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program"

# macOS
dotnet build -c Release -p:KSPDir="$HOME/Library/Application Support/Steam/steamapps/common/Kerbal Space Program"

# Linux
dotnet build -c Release -p:KSPDir="$HOME/.steam/steam/steamapps/common/Kerbal Space Program"
```

`RendezvousPlot.dll` is copied automatically into
`<KSPDir>/GameData/RendezvousPlot/Plugins/`.

## Install (without building)

Drop the DLL at:

```
<KSPDir>/GameData/RendezvousPlot/Plugins/RendezvousPlot.dll
```

ClickThroughBlocker must also be installed (it provides
`000_ClickThroughBlocker/Plugins/ClickThroughBlocker.dll`).

## Usage

1. Launch a vessel and put it in orbit.
2. Select another vessel as your target.
3. Click the RendezvousPlot icon in the application launcher.
4. **Window** slider: how many target orbits of trajectory to propagate.
5. **Past frac** slider: how much of the window is before "now".
6. **Manual scale** toggle: switch from auto-fit to fixed ±km ranges.

Create maneuver nodes as normal; the post-burn path appears dashed.

## Visual legend

| Element                    | Color/Style                |
|----------------------------|----------------------------|
| Target                     | Yellow `+` at origin       |
| Chaser (current)           | White dot                  |
| Current orbit (sunlit)     | Solid blue line            |
| Current orbit (eclipsed)   | Solid dim blue line        |
| Post-maneuver (sunlit)     | Dashed green line          |
| Post-maneuver (eclipsed)   | Dashed dim green line      |
| Maneuver point             | Magenta diamond            |
| Zero-axis lines            | Dim gray                   |
| Tick marks                 | Slightly brighter gray     |
| Tick labels                | km values, light gray text |

## Readouts

- Below the altitude plot: current along & altitude (km)
- Below the cross plot: current along & cross (km)
- Rate line: along/alt/cross rate in m/s — what an operator wants for
  proximity ops. Negative *along rate* = closing on V-bar.

## Limitations

- SOI transitions of the chaser's *current* orbit (i.e., without a maneuver
  node) aren't followed. Only maneuver-node patches are walked.
- No persistence — window position and slider values reset between scenes.
- No closest-approach marker (yet).

## License

MIT.

## Files

- `src/RendezvousPlot.cs` — addon, LVLH math, texture renderer
- `RendezvousPlot.csproj` — MSBuild project
