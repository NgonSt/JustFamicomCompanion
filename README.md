# Just Famicom Companion

A small Windows application that serves one user-selected iNES ROM to the
Just Famicom console in VRChat over loopback HTTP.

The app listens only on `127.0.0.1`. It does not upload or bundle ROM files.

## Development notice

OpenAI Codex is used to assist with coding and development of this project.
Changes suggested or generated with Codex are reviewed and maintained by the
repository owner.

## Download

Download `just-famicom-companion.exe` from the repository's **Releases** page.
It is a self-contained Windows x64 executable and does not require a separate
.NET installation.

## Run

```powershell
dotnet run --project .\src\ChiptunePlayer.Companion\ChiptunePlayer.Companion.csproj
```

1. Select or drop a compatible `.nes` file into the window.
2. In VRChat, insert the Blank Cartridge into the console.
3. Click **Copy URL**.
4. Paste the URL into the world's URL field, then interact with the console to
   start the game.
5. Once the game starts, you can close the companion app.

VRChat must have **Allow Untrusted URLs** enabled. Closing the companion window
also stops the loopback server. The app never listens on a LAN interface.
Use the language button in the upper-right corner to switch between English
and Japanese. Japanese is selected automatically when Windows uses Japanese.

## Compatibility

The preflight check mirrors the current `NesCart.LoadBytes` boundary:

- iNES 1.0
- Mappers 0 through 4
- Maximum response size of 2 MiB
- Mapper-specific PRG/CHR size restrictions

The emulator remains authoritative and validates the downloaded bytes again.

## Test

Building from source requires Windows and the .NET 8 SDK.

```powershell
dotnet run --project .\tests\ChiptunePlayer.Companion.Tests\ChiptunePlayer.Companion.Tests.csproj -c Release
dotnet run --project .\tests\ChiptunePlayer.Companion.ClipboardTests\ChiptunePlayer.Companion.ClipboardTests.csproj -c Release
dotnet build .\src\ChiptunePlayer.Companion\ChiptunePlayer.Companion.csproj -c Release
```

## Publish a standalone Windows executable

```powershell
dotnet publish .\src\ChiptunePlayer.Companion\ChiptunePlayer.Companion.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o .\publish\win-x64
```

The published executable is `just-famicom-companion.exe`.

Pushing a tag whose name starts with `v` (for example, `v1.0.0`) runs the
GitHub release workflow. It tests the app, publishes the standalone executable,
creates a SHA-256 checksum, and attaches both files to a GitHub Release.
