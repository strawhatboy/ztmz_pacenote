# AppImage Development Build

AppImage is the primary packaging target for the first native SteamOS build.
Unlike the Flatpak development package, it runs with the normal permissions of
the current user, so the native Linux game monitor can inspect `/proc` and find
Steam Proton games without a host lifecycle relay.

## Build

For a NativeAOT release, run `bash build/package-avalonia-nativeaot.sh` with
7-Zip, curl and appimagetool on PATH. The script verifies the bundled co-driver
against the release manifest and writes
`artifacts/ZTMZ-PacenoteTool-Avalonia-<version>-linux-x64.AppImage`.

Run the build on an x86_64 Linux host with the .NET 10 SDK:

```bash
sudo apt install g++-mingw-w64-x86-64-posix binutils-mingw-w64-x86-64 # Ubuntu
git submodule update --init -- tools/ACRPacenoteTrace/third_party/minhook
chmod +x packaging/appimage/build-appimage.sh
APPIMAGETOOL=/path/to/appimagetool \
  packaging/appimage/build-appimage.sh
```

The script creates a self-contained Avalonia 12 + FluentAvalonia desktop
publish, packages the portable Codemasters plugin, official `data.zdb`,
localization files, Web Dashboard client and packages, fonts, pacenote icons,
the default co-driver, and the default profile, then writes the AppImage under
`artifacts/appimage/output`.

Developer builds (`build/build-linux-avalonia.sh`) and AppImage packaging call
the same `build/publish-linux-avalonia.sh` pipeline. It builds the Proton
helpers, publishes Avalonia, stages the verified official pacenotes and checks
`build/linux-payload.json`. AppImage packaging then adds release resources and
desktop integration. Check an existing publish with:

```bash
python3 build/verify-linux-payload.py artifacts/avalonia-linux
```

The Windows x64 ACR bridge helpers are cross-compiled with MinGW-w64 on the
build host and bundled for execution inside the game's Proton prefix. To reuse
a bundle built on Windows or previously cross-compiled, set
`ZTMZ_ACR_BRIDGE_SOURCE=/absolute/path/to/ACRExperimentalBridge`; this skips
cross-compilation. The complete Windows .NET reader is built and packaged
under `games/ACRProton`; `ZTMZ_ACR_RELAY_SOURCE` reuses that complete bundle.
See `Docs/ACRBridgeBuild.md` for standalone build commands
and compiler overrides. Compilation does not replace testing with ACR under
Proton.

WRC7, WRC9 and WRC Generations use a shared Windows relay and .NET runtime,
with a separate native bridge pair for each game. These are built on Linux and
staged under `games/KTProton`. To reuse the complete bundle, set
`ZTMZ_KT_BRIDGE_SOURCE` to its absolute path. See `Docs/KTProton.md` for the
developer publish command and remaining Proton/gameplay validation. The build
also accepts `DOTNET=/path/to/dotnet` and falls back to the local SDK under
`artifacts/tooling/dotnet` when dotnet is not on PATH.

DiRT Rally 2.0's read-only supplemental helper is also built and staged under
`games/DR2Proton`. Set `ZTMZ_DR2_BRIDGE_SOURCE` to reuse a self-contained Windows
x64 bundle. UDP and stored pacenotes remain native; see [DR2 Proton support](../../Docs/DR2Proton.md)
for setup and the remaining stage validation.

By default the release resources are read from `~/.local/share/ztmz`. Override
that root with `ZTMZ_PACKAGE_DATA_HOME`, or set
`ZTMZ_DEFAULT_CODRIVER_SOURCE` and `ZTMZ_DEFAULT_PROFILE_SOURCE` separately.

`ztmz.png` is the correctly sized 512 px Linux packaging derivative of the
current product icon. The AppDir installs it as
`com.ztmz.PacenoteTool.png` so the icon name matches the Wayland application ID
and desktop entry ID. Regenerate it when the canonical artwork changes.

Use an explicit development version when required:

```bash
ZTMZ_APPIMAGE_VERSION=2.99.99.46-dev \
APPIMAGETOOL=/path/to/appimagetool \
  packaging/appimage/build-appimage.sh
```

Build only the AppDir when appimagetool or FUSE is unavailable:

```bash
ZTMZ_APPDIR_ONLY=1 packaging/appimage/build-appimage.sh
artifacts/appimage/ZTMZ_PacenoteTool.AppDir/AppRun
```

The AppImage can also use the runtime's extract-and-run fallback:

```bash
./ZTMZClub_PacenoteTool_2.99.99.45-x86_64.AppImage --appimage-extract-and-run
```

## Runtime Data

The package is read-only. Runtime data remains in the XDG data root, normally
`~/.local/share/ztmz`, and can be overridden with `ZTMZ_DATA_HOME`. Packaged
resources are resolved through `ZTMZ_RESOURCE_HOME` inside the AppImage.

The desktop host uses Avalonia's X11 backend by default, including through
XWayland on Wayland desktops. Native Wayland remains experimental and can be
enabled explicitly with `ZTMZ_DISPLAY_BACKEND=wayland` when `WAYLAND_DISPLAY`
is available.

The AppImage opens the Avalonia desktop host without a terminal. The separate
`ZTMZ.PacenoteTool.Linux` project remains available for command-line bootstrap,
telemetry, and audio diagnostics during development.
