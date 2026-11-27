# Field Atlas Windows release checks

Tested November 26, 2026 on Windows 11 25H2, build 26200, with an Intel Core Ultra 9 275HX. The release contains the .NET 10.0.15 x64 Windows Desktop runtime and the NTIA ITM v1.4 x64 DLL.

## Propagation

| NTIA point-to-point case | Expected loss (dB) | Computed loss (dB) | Native warning flags |
|---|---:|---:|---:|
| 1 | 207.65 | 207.6548 | 0x000 |
| 2 | 157.10 | 157.1037 | 0x400 |
| 3 | 178.53 | 178.5293 | 0x000 |
| 4 | 183.26 | 183.2556 | 0x000 |
| 5 | 218.91 | 218.9077 | 0x600 |

All five results match the published precision. The 130 dB reference path with 2 dBi TX gain, 1 dB TX loss, and zero RX gain and loss yields −89.00 dBm at 10 W and −92.01 dBm at 5 W. The input checks also cover invalid antenna height and missing terrain.

## Real elevation path

For a 17.881 km path west of Boulder at 146.52 MHz, the app returned 128.1810 dB. The independent NTIA command-line driver displayed 128.2 dB. Both returned zero warnings. An independent reconstruction matched all 200 sampled elevations within 0.000001 m. The saved fixture includes the endpoints, original source-grid excerpt, profile, model settings and driver output. [Colorado path fixture](tests/fixtures/usgs-path/README.md)

## Map and terrain

| Regional site | Valid receiver locations | Locations with unavailable data |
|---|---:|---:|
| Boulder, Colorado | 28,956 | 0 |
| Anchorage, Alaska | 28,956 | 0 |
| Honolulu, Hawaii | 3,998 | 24,958 |
| San Juan, Puerto Rico | 19,297 | 9,659 |

The 192 × 192 grid excludes cell centers outside the 1–50 mile range. The Honolulu and San Juan runs completed all terrain requests. Missing source elevations along some paths limit coverage in those regions.

Checks covered both exact distance limits and neighboring points, map projection and overlay placement across the date line, individual cells against a direct path calculation, terrain gaps, tile boundaries, sea-level and below-sea-level samples, cursor readouts, and zoom refinement. Cancelling a terrain request, retrying a partially loaded grid, repairing a damaged cache, and reopening a populated cache offline all passed. A retry fetched only the failed tile.

## Timing and station updates

The default Boulder station produced its first map in 8.14 s with an empty terrain cache and 0.64 s on a subsequent launch. Terrain was ready after 7.73 s and 0.43 s respectively. On the populated run, four zoom levels added 17,626 receiver estimates in 0.41 s including the 280 ms map-settling delay. Doubling transmitter power repainted the heatmap in 0.53 ms. The desktop check exercised overlapping zoom requests, antenna-height changes and rapid transmitter moves.

The controlled comparison below uses identical receiver locations and a new temporary elevation cache. Times include ground data access and native computation. They exclude window startup, basemap rendering and the zoom-settling delay. Network and upstream caching affect download times.

| Boulder, 944 × 686 map, zoom 12 detail | Empty local cache | Populated local cache |
|---|---:|---:|
| Ground elevations ready | 0.617 s | 0.026 s |
| Ground elevations plus 28,956 regional estimates | 0.873 s | 0.128 s |
| Additional computation for 18,446 visible estimates | 0.018 s | 0.018 s |

The regional default spaces receivers roughly 0.52 mi apart. At zoom 12 the 160-column detail grid spaces them about 0.11 mi apart at this latitude. These defaults gave a responsive regional view and finer valley coverage on the test PC. Run the desktop checks with `-- --benchmark` to repeat the controlled test.

## Pinned comparison and window layout

The native window passed the Boulder comparison at 1240 × 820 and 800 × 575. At minimum size, the pin read −92.9 dBm at 25 W and −89.9 dBm at 50 W. The change read +3.0 dB after Apply and +6.0 dB after entering 100 W and pressing Enter. Inspecting a second spot, dragging the map and refining the viewport preserved the original reference. [Default window](artifacts/verification/desktop.png) · [Minimum window](artifacts/verification/compact.png) · [Details open](artifacts/verification/compact-details.png)

The live desktop checks also cover keyboard disclosure, form scrolling, inline validation, staged transmitter moves and changing power during antenna-height calculations. Controlled terrain loads exercise a partial response, an interrupted retry, a complete failure and recovery with an unapplied draft. [Window checks](tests/DesktopChecks/WindowWorkflowChecks.cs) · [Recovery checks](tests/DesktopChecks/CoverageRecoveryChecks.cs)

## Address entry and touchpad zoom

Searching for Boulder Public Library by name returned three matches with branch names and street addresses. The result list and Apply button were accessible at both window sizes. Independent transmitter and receiver lookups for the Boulder and Louisville library addresses placed them 8.39 miles apart. At 25 W the receiver showed −90.7 dBm. The desktop checks cover keyboard selection, concurrent searches, canceled requests, offline errors and manual coordinate overrides. [Search results](artifacts/verification/address-search.png) · [Minimum-size search](artifacts/verification/address-search-compact.png) · [Applied locations](artifacts/verification/address-locations.png) · [Address checks](tests/DesktopChecks/AddressChecks.cs)

In both window sizes, twelve native Windows wheel messages of 10 units each produced one zoom level and preserved the geographic location under the pointer. Timing checks covered rapid full-detent bursts, direction changes and pauses. [Zoom checks](tests/DesktopChecks/MapChecks.cs)

## Standalone release

An external Windows UI Automation test extracted the ZIP to a fresh directory, pointed both .NET runtime lookup variables to an empty folder, and launched the executable. It verified that the running process loaded the host, CLR and ITM DLL from the extracted package. Zero transmit power produced an inline field error and left the applied station at 25 W. A Boise site produced 28,956 regional estimates, and a closer view produced 14,964 detailed estimates.

The archive was tested on this Windows installation. Testing on a separate clean Windows installation and comparison against on-air measurements remain outstanding. [External smoke test](tests/PackageSmoke.ps1) · [Tested archive checksum and output](artifacts/verification/package-smoke.txt)
