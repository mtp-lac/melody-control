# Building Melody Control

Use Windows x64 and the .NET 10 SDK pinned in `global.json` with Windows Desktop support. Run the following from the repository root.

```powershell
.\build.ps1
```

The script restores packages, runs the protocol, editing and simulated WPF checks and creates a self-contained portable app, ZIP and SHA-256 checksums under `dist/`. GitHub Actions builds the same package on Windows. `.\build.ps1 -Offline` uses an existing local NuGet feed in `.build/nuget-feed`. A fresh checkout needs an online restore or a separately populated feed.

## Development

```powershell
dotnet run --project tests/Melody.Tests -c Release -r win-x64
dotnet run --project tests/Melody.UiSmoke -c Release -r win-x64 -- --simulate
dotnet run --project src/Melody.Control -c Release -r win-x64 -- --offline
```

Run tests from the repository root so they can read the captured report fixture. The simulated UI check uses the production WPF views and writes screenshots and results to `.build/ui/`. Running the UI harness without `--simulate` reads a connected Melody and writes local reports to `docs/gui-*`. The command-line utility under `tools/Melody.Probe` also reads a connected device by default.

The app’s `--offline` flag skips automatic USB connection at startup. Omitting it starts a normal device read. The build script’s `-Offline` flag only controls package restore.

See [validation notes](VALIDATION.md) for the distinction between simulated writes and physical device testing.
