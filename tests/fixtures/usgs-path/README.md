# Colorado terrain reference

The path runs east from the foothills west of Boulder to the plains. The transmitter is at 40.025° N, 105.390° W. The receiver is at 40.025° N, 105.180° W. The great-circle distance is 17,881.323331 m on a sphere with a mean radius of 6,371,008.8 m.

## Source elevations

On November 26, 2026, the USGS 3DEP bare-earth service returned the ground elevations in meters. The request selected the geographic box from 105.5° W to 105° W and 40° N to 40.5° N, with 544 columns and 720 rows in WGS 84. It used bilinear resampling, a Float32 BIP export, the identity raster function, and the service’s validity mask. Every source cell used by this path was valid. [Exact USGS raster request](https://elevation.nationalmap.gov/arcgis/rest/services/3DEPElevation/ImageServer/exportImage?bbox=-105.5%2C40%2C-105%2C40.5&bboxSR=4326&imageSR=4326&size=544%2C720&adjustAspectRatio=false&format=bip&pixelType=F32&renderingRule=%7B%22rasterFunction%22%3A%22None%22%7D&interpolation=RSP_BilinearInterpolation&f=image)

The original response had SHA-256 digest `a62660c49f31a4d45e8a40d4c5c008bd566c3aa2d8a6f76ef9c9f0b945d04fc0`. USGS updates its live mosaic. The saved excerpt allows the comparison to run offline against the original terrain.

`source-grid.csv` holds the 230 columns and two rows that cover every interpolation footprint along the path. The first value belongs to column 119, row 683, counting from zero at the northwest corner of the full tile. Each value represents the center of its pixel. Columns increase eastward and rows increase southward. The file contains numeric values without a header.

## Terrain profile and radio settings

`profile.csv` is a single NTIA PFL record. The first two values are the 199 intervals and their length of 89.855896137928 m. The remaining 200 values are elevations at evenly spaced points on the great circle, bilinearly interpolated from the saved source cells. The transmitter ground elevation is 2265.281538 m. The receiver ground elevation is 1598.682786 m.

Use 146.52 MHz with a transmitter 9.144 m above ground and a receiver 1.524 m above ground for the driver comparison. Use vertical polarization, climate 5, surface refractivity 301 N-units, relative permittivity 15, conductivity 0.005 S/m, variability mode 1, and time, location, and situation percentages of 50.

Map services and data available from U.S. Geological Survey, National Geospatial Program.

## NTIA reference result

The official x64 NTIA driver v1.4 reported **128.2 dB** of basic transmission loss over this path, with return code 0 and warning flags 0. The driver displays one decimal place. The production binding is checked against that value within 0.05 dB in `tests/RadioReferenceTests.cs`. This comparison verifies the software's use of the sampled terrain. [NTIA v1.4 release](https://github.com/NTIA/itm/releases/tag/v1.4)

To repeat the reference run, extract the release's `x64.zip`, keep `ITMDrvr.exe` alongside its supplied `itm.dll`, and run the following from this fixture directory using the full path to the driver. The original report is saved in `driver-output.txt`.

```text
ITMDrvr.exe -i driver-input.txt -t profile.csv -o comparison.txt -mode P2P -dbg
```
