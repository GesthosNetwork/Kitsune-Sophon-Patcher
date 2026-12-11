# Kitsune-Sophon-Patcher

A lightweight tool for extracting Sophon LDiff update data, applying HDiffPatch updates, and verifying game files.


## Compile Instructions

1. Install the [.NET 11.0 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).
2. Run `Compile.bat`.
3. Output will be in the `bin` folder.


## How to use

1. Place `SophonPatcher.exe`, the `ldiff` folder (containing the chunk files), and the manifest file in the same directory as the game's executable.

For example:

```
├── ldiff/
│   ├── 8e4fa912116c2d47_73824b34872655ab42f97ecdf8a8ce34
│   ├── 94106d9dad9fd201_8ca9d67c7434395ebefaf88233c15223
│   └── ......
├── manifest_8175887eb468c10f_f99d7b450a9b375ba3de38f8b7dbbc52
├── StarRail_Data/
├── config.ini
├── GameAssembly.dll
├── HoYoKProtect.sys
├── mhypbase.dll
├── pkg_version
├── StarRail.exe
└── SophonPatcher.exe
```

```
├── ldiff/
│   ├── 74cf4ad4c3433b9a_884570691ad2c996b0be70ff6a77d285
│   ├── 7d4e53eb53c76637_812ea08b4ff526e6e57be47fae068a5e
│   └── ......
├── manifest_2ae2a243f1a9dd37_a19a2c4933f329d5105296ca893bc03c
├── ZenlessZoneZero_Data/
├── amd_ags_x64.dll
├── amd_fidelityfx_dx12.dll
├── Audio_English(US)_pkg_version
├── config.ini
├── file_category_launcher
├── GameAssembly.dll
├── HoYoKProtect.sys
├── ......
├── UnityPlayer.dll
├── version_info
├── ZenlessZoneZero.exe
└── SophonPatcher.exe
```

```
├── ldiff/
│   ├── 8986170f4b11aa26_1ef5a583d07d0761035b73e09380800e
│   ├── f2b621f3c83498d5_e0bc21d1f6722e6dcdcb0b6962337ab9
│   └── ......
├── manifest_970ab33634a4ad35_4cd820f02ceb071ff8a666caaa7e2e45
├── GenshinImpact_Data/
├── GenshinImpact.exe
├── config.ini
├── HoYoKProtect.sys
├── mhypbase.dll
├── pkg_version
├── rtlbase.dll
└── SophonPatcher.exe
```

The manifest can be named `manifest` or `manifest_<hash>_<hash>`.

ZIP, RAR, 7z, and TAR.GZ (`.tar.gz` or `.tgz`) archives are supported. TAR.GZ archives are decompressed in two stages: the gzip layer is expanded first, then the resulting TAR archive is extracted into the game folder. You can bundle the `ldiff` folder (containing the chunk files) and the `manifest` file into a single archive. When you run `SophonPatcher.exe`, the archive contents will be extracted directly into the game folder.

For example:

```
├── GenshinImpact_Data/
├── Audio_English(US)_pkg_version
├── config.ini
├── GenshinImpact.exe
├── HoYoKProtect.sys
├── mhypbase.dll
├── pkg_version
├── rtlbase.dll
├── audio_en-us_7.1.0_7.2.0_ldiff.zip
├── game_7.1.0_7.2.0_ldiff.zip
└── SophonPatcher.exe
```

Archives without LDiff data and a manifest are treated as regular content archives and extracted directly.

2. Run `SophonPatcher.exe`.

- Overview of the update process:

```
LDiff update
        |
        v
Read manifest and physical chunks
        |
        v
Extract HDiff segments and reconstruct new-file payloads
        |
        v
Apply HDiff patches to existing files
        |
        v
Validate target size and MD5
        |
        v
Verify package files
```

After an update has been processed successfully, the `ldiff` folder and manifest file are automatically removed to free disk space.


## Command-line reference

| Command | Description |
|---|---|
| `SophonPatcher.exe --extract` or `-e` | Extract Patch-manifest data only, including reconstructing HDiff-encoded new files, or reconstruct complete files from Chunk manifests. Skip HDiff application and final verification. |
| `SophonPatcher.exe --verify` or `-v` | Verify all supported package manifests; do not apply patches. |
| `SophonPatcher.exe --verify --pkg_version` | Verify only the specified package manifest. The manifest name can be any filename in the game directory. |
| `SophonPatcher.exe -v --Audio_Japanese_pkg_version` | Alias form for verifying only the specified package manifest. |
| `SophonPatcher.exe --help` or `-h` | Display available options and usage information. |

With no arguments, the application runs the full extraction and patching workflow when an archive or an existing `ldiff` folder with a manifest is present. When neither is found, it automatically switches to verify-only mode.


## Notes

- All `.zip`, `.rar`, `.7z`, `.tar.gz`, and `.tgz` files beside `SophonPatcher.exe` are treated as update archives. Move unrelated archives out of the game folder before running the application.
- Each LDiff archive is processed separately because its manifest and `ldiff` cache are extracted into the same game directory.
- Extracted archive contents are written to the game directory.
- Final verification is skipped when no supported `pkg_version` files are found.
- Both Sophon Chunk manifests and Sophon Patch manifests are supported.
- Chunk manifests reconstruct complete files directly from their Zstandard-compressed chunks. Files with missing chunks are skipped, while available chunks and reconstructed files are checksum-validated.
- Patch manifests use source-version selection, HDiff segment extraction, patch application, and final verification.
- New-file payloads in Patch manifests can contain either raw file data or HDiff-encoded data. Raw payloads are extracted directly, while `HDIFF13&zstd` payloads are reconstructed through HDiffPatch.
- Reconstructed new files are validated against their declared target size and MD5 before being committed to the output directory.
- HDiffPatch is also used to apply updates to existing files.
- The built-in Protocol Buffers wire-format reader replaces protobuf-net, removing its reflection-based serializer path and associated trimming concerns without warning suppression.
- Game and version compatibility still depends on the manifest and payload formats used by the update. Not every game or release has necessarily been tested.


## Changelog

### v1.0.4

- Added automatic verify-only mode when the application is launched without arguments and no supported archive or existing LDiff input is found.
- Added targeted package verification with `--verify --<manifest_name>` and the `-v` alias, allowing a single package manifest to be verified independently.
- Fixed false unlisted-file detection during targeted verification by comparing installed files against entries from all available package manifests, while keeping integrity checks limited to the selected manifest.
- Added support for `.tar.gz` and `.tgz` archives.
- Added automatic removal of `SDKCaches` and `webCaches` before verification.
- Updated progress output to display percentages with two decimal places. 


## Disclaimer

This project is developed and maintained independently. It is not affiliated with, endorsed by, or associated with HoYoverse, Cognosphere, or any game developer, publisher, or official launcher. The software is intended for personal update management, testing, research, and archival purposes. Users are responsible for obtaining and using their game update data lawfully.


## Credits

- [7-Zip](https://www.7-zip.org)
- [HDiffPatch](https://github.com/sisong/HDiffPatch)
