# Field Atlas

Field Atlas is a standalone Windows x64 desktop simulator for a single amateur radio transmitter. It maps estimated outdoor received power from 1 to 50 statute miles at 146.52 MHz, the U.S. 2-meter simplex calling frequency. [ARRL band plan](https://www.arrl.org/band-plan)

## Run the Windows app

Extract the entire release ZIP into a folder and open **FieldAtlas.exe**. Keep the executable and its accompanying files together. The package includes the .NET desktop runtime and the x64 propagation library. An internet connection is needed to load new USGS terrain and topographic maps.

1. Click a spot within the Boulder coverage rings to inspect its signal in dBm, or enter the receiver’s street address or latitude and longitude and choose **Apply station settings**. The **RX** marker identifies the selected receiver. Choose **Pin reading** to save a reference you can compare while inspecting other locations.
2. Change transmitter power from 25 W to 50 W, then choose **Apply station settings** or press **Enter** in a station field. The pinned change will be about **+3.0 dB**. At 100 W it will be **+6.0 dB** against the original 25 W reading. In a narrow window, open **Details** to see the saved and current readings together.
3. To change either location, enter a street address or place name and choose **Find**. Click a match to fill in its coordinates. With the keyboard, **Enter** searches, **↑** and **↓** move between matches, **Enter** chooses, and **Esc** dismisses. Choose **Apply station settings** to use both locations and all radio edits together. You can also enter decimal coordinates, pick the transmitter with **Move transmitter**, or apply both typed addresses in one step. When an address needs review, choose a match and apply again.
4. Drag to pan. Two-finger scrolling and the mouse wheel zoom around the pointer. Small touchpad movements accumulate and rapid bursts are paced. **+** and **−** change the zoom by one level per press. With the map focused, arrow keys pan and **Enter** picks the center. **Site** returns to the transmitter, and **Escape** cancels site placement.

Typing stays local. **Find**, **Enter** in a new address, or **Apply** with an unresolved address sends the query to Photon. Include a city or postal code to narrow the matches. Editing a coordinate switches that location to manual entry. [Photon address search](https://photon.komoot.io/) · [© OpenStreetMap contributors](https://www.openstreetmap.org/copyright)

The default transmitter uses a 30 ft antenna, 2 dBi gain and 1 dB cable loss. The receiver starts at 5 ft with 0 dBi gain and 0 dB loss. Power, gain and cable-loss edits reuse the existing paths. A new site or antenna height clears the old coverage colors while the topography, markers and saved reading stay visible. **Retry coverage** repeats a failed calculation at the applied station. Elevations and topographic tiles are cached under `%LOCALAPPDATA%\SignalStrengthSimulator`.

The legend uses a fixed dBm scale. Hatching marks unavailable terrain paths or model results. The area inside the 1-mile ring and beyond the 50-mile ring lies outside the modeled range. Map colors sample grid-cell centers. Inspection calculates a path to the exact selected coordinates, so its value can differ slightly from the surrounding color.

## Model and terrain

The app calls NTIA’s Longley–Rice Irregular Terrain Model v1.4 in point-to-point mode. Each receiver uses a great-circle terrain profile with samples at most 90 m apart, including both endpoints. The elevations come from numeric USGS 3DEP exports with approximately 77 m grid spacing. Interpolation preserves valid zero and negative elevations. A missing required sample marks that path unavailable. [NTIA model and source](https://github.com/NTIA/itm/tree/v1.4) · [USGS 3DEP elevation service](https://elevation.nationalmap.gov/arcgis/rest/services/3DEPElevation/ImageServer)

Received power in dBm equals `30 + 10 log₁₀(watts) + Tx gain − Tx cable loss − ITM basic transmission loss + Rx gain − Rx cable loss`. The estimate assumes azimuth-independent gain, vertical polarization, continental temperate climate, surface refractivity of 301 N-units, relative permittivity of 15, and ground conductivity of 0.005 S/m. Variability mode is 1, with time, location and situation set to 50%. Buildings, canopy, indoor penetration and local interference are outside the model. Actual reception also depends on the receiving equipment and local conditions. [NTIA ITM parameters](https://github.com/NTIA/itm/tree/v1.4)

The regional grid is 192 × 192, about 0.52 miles between receiver locations across the diameter. A smaller viewport gets up to 160 × 160 fresh estimates over the visible portion of the region. Zooming changes the distance between receiver locations while retaining the same source elevation resolution. The map uses USGS topography and runs in a native WPF control. Map services and data available from U.S. Geological Survey, National Geospatial Program. [USGS topographic basemap](https://basemap.nationalmap.gov/arcgis/rest/services/USGSTopo/MapServer)

## Build and verify

Use the .NET 10 SDK on Windows x64. Run these PowerShell commands from the project folder.

```powershell
.\build.ps1 -Publish
dotnet run -c Release --project tests/RadioReferenceTests.csproj
dotnet run -c Release --project tests/TerrainChecks/TerrainChecks.csproj
dotnet run -c Release --project tests/DesktopChecks/DesktopChecks.csproj
```

Publishing creates the application and portable ZIP under `artifacts`. Append `-- --live` to the terrain or desktop check to use live USGS data. Add `--addresses` to the live desktop check to exercise both address fields against the public geocoder using two Colorado libraries. The desktop check also accepts `-- --sites` for Anchorage, Honolulu and San Juan.

The radio, geographic calculations, terrain access, and map presentation live in separate modules. Additional bands can supply a different station frequency in MHz to the same propagation engine. The desktop MVP exposes the 146.52 MHz preset.
