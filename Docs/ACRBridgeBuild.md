# Building the ACR bridge

The two native Windows x64 bridge binaries are generated artifacts, not Git inputs.
`ZTMZ.PacenoteTool.AC` imports `build/ACR.NativeBridge.targets`: ordinary
`dotnet build` and `dotnet publish` compile them incrementally on Windows with
Visual Studio C++ build tools (located using vswhere). Outputs live under the
project's intermediate directory, isolated by build configuration and framework.
Both desktop hosts stage the provider and bridge into `games/ACRExperimentalBridge`.
The WPF batch scripts use those same project outputs, without another native build.

The bundle contains `ACRFmodLivePacenoteBridge.dll`,
`ACRPacenoteTraceInjector.exe`, and the tracked
`acr-live-bridge.manifest.json`. Missing binaries fail the build rather than
silently producing an incomplete package.

## Linux / AppImage

These are Windows x64 binaries even on Linux. The separate managed Proton
helper runs the complete shared ACR reader; build it with
`bash build/build-acr-proton.sh`. Linux publishing also requires its output via
`-p:AcrProtonBundleDirectory=/absolute/path/to/helper`. The developer and AppImage
scripts build and package both bundles automatically.

### Cross-compile on Ubuntu

From the repository root:

```sh
sudo apt install g++-mingw-w64-x86-64-posix binutils-mingw-w64-x86-64
git submodule update --init -- tools/ACRPacenoteTrace/third_party/minhook
bash tools/ACRPacenoteTrace/build-internal.sh
```

The output bundle is `tools/ACRPacenoteTrace/bin/internal-bridge`. Pass another
output directory as the script's sole argument if needed. The script compiles
MinHook as C and the helpers as C++20, links the compiler/thread runtimes
statically, checks Windows x64 PE format and imported DLLs, and copies the
tracked game compatibility manifest alongside the binaries. No Windows SDK or
Visual Studio installation is required.

The default compiler names select Ubuntu's POSIX-thread MinGW variant because
the helpers use `std::thread` and `std::mutex`. On other distributions, override
`ZTMZ_MINGW_CC`, `ZTMZ_MINGW_CXX`, and `ZTMZ_MINGW_OBJDUMP` with compatible
Windows x64 MinGW tools. These variables accept executable names or paths,
without additional arguments.

Use the resulting bundle to build the shared reader and publish:

```sh
ZTMZ_ACR_BRIDGE_SOURCE="$PWD/tools/ACRPacenoteTrace/bin/internal-bridge" \
  bash build/build-acr-proton.sh
dotnet publish src/ZTMZ.PacenoteTool.Avalonia -c Release -r linux-x64 \
  -p:AcrBridgePrebuiltDirectory="$PWD/tools/ACRPacenoteTrace/bin/internal-bridge" \
  -p:AcrProtonBundleDirectory="$PWD/artifacts/acr-reader-proton"
```

The AppImage script cross-compiles this bundle automatically when
`ZTMZ_ACR_BRIDGE_SOURCE` is unset. An explicit absolute path reuses an existing
bundle and does not require MinGW on the packaging host. The other AppImage
prerequisites, including .NET 10 and release resources, still apply.

Successful compilation and import checks do not establish game compatibility.
Validate DLL loading, injection, FMOD hooks, and telemetry using the game's
Proton version before distributing a release; see `Docs/ACRProtonRelay.md`.

### Build on Windows

Build from the same source revision:

```powershell
dotnet build src/ZTMZ.PacenoteTool.AC -c Release -f net10.0
```

Transfer `src/ZTMZ.PacenoteTool.AC/bin/Release/net10.0/ACRExperimentalBridge`
to an artifact directory on the Linux build host, then pass its absolute path:

```sh
dotnet publish src/ZTMZ.PacenoteTool.Avalonia -c Release -r linux-x64 \
  -p:AcrBridgePrebuiltDirectory=/path/to/ACRExperimentalBridge \
  -p:AcrProtonBundleDirectory=/path/to/acr-reader-proton
```

The same property works with `dotnet build`, and must be forwarded by any
packaging wrapper invoking MSBuild. The AppImage script accepts it through
`ZTMZ_ACR_BRIDGE_SOURCE=/absolute/path/to/ACRExperimentalBridge`.
When a prebuilt bundle is supplied, no native compiler is invoked on Linux.
A missing or incomplete supplied bundle produces a build error. Keep artifacts
outside source control; refresh them when native sources change.

For a native-only developer build, `tools/ACRPacenoteTrace/build.bat internal-bridge`
writes to `tools/ACRPacenoteTrace/bin/internal-bridge`, never the source tree.
