# Third-party notices

DCCW++ is licensed under [GPL-3.0-only](LICENSE). This file records third-party material that is redistributed with the DCCW++ source tree or its MSIX packages.

## CIE 1931 colour-matching data

`src/DccwPlus.Core/Colorimetry/Cie1931.cs` contains a numeric table of the CIE 1931 2-degree standard observer colour-matching functions, at 5 nm from 360 nm to 830 nm.

- Source: CIE 2019, *Colour-matching functions of CIE 1931 standard colorimetric observer*.
- Copyright: (c) CIE, International Commission on Illumination.
- Identifier: DOI [10.25039/CIE.DS.xvudnb9b](https://doi.org/10.25039/CIE.DS.xvudnb9b).
- License: [Creative Commons Attribution-ShareAlike 4.0 International](https://creativecommons.org/licenses/by-sa/4.0/) (CC BY-SA 4.0).

DCCW++ redistributes the values as a transcription in source form. The table derives the spectral locus and the fill of the CIE 1931 chromaticity diagram. DCCW++ does not verify the transcribed values against the CIE original, and neither CIE nor the DCCW++ project warrants the table. The table stays under CC BY-SA 4.0 wherever it is redistributed. CC BY-SA 4.0 section 2(a)(5)(B) allows adaptations to be licensed under the GNU General Public License version 3; the DCCW++ code around the table is GPL-3.0-only.

The diagram fill in `src/DccwPlus.Core/Colorimetry/CieDiagram.cs` is DCCW++'s own sRGB approximation for orientation. It is not a CIE-published rendering and is not colorimetrically accurate.

## NuGet dependencies

Redistributed SDK, runtime and library packages are staged into the `ThirdParty` directory of each MSIX by `scripts/Stage-ThirdPartyNotices.ps1`. `ThirdParty/index.json` records the resolved package versions, the license expression or license URL for each package, and the SHA-256 digest of every notice document copied into the package.

## Reference material that is not redistributed

The user interface follows [WinUI Gallery](https://github.com/microsoft/WinUI-Gallery) conventions. [RunOnce](https://github.com/Water-Run/RunOnce) is the reference for Microsoft Store packaging, and Clash# is a reference for language selection and fallback. No code, assets or product identity from these projects is included in DCCW++, and DCCW++ runs independently of them and of `dccw.exe`.

## Photographs

Bundled reference photographs are not part of the current packages. Their attribution and license records are maintained separately; see [docs/PHOTOGRAPHY.md](docs/PHOTOGRAPHY.md).
