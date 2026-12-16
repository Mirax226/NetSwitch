# NetSwitch

NetSwitch is a portable Windows network monitor and failover utility. It supports Smart Auto, Priority, and Manual mode. It uses .NET 10 LTS, Windows Forms, Windows IP Helper, Winsock, and local JSON. The x64 release includes its runtime.

## Run

Open `NetSwitch.exe`. The app starts in monitoring mode. Select **Enable Switching** and approve Windows UAC to let NetSwitch change default routes in the current session. **Restore Windows Defaults** restores the route metrics saved by NetSwitch and disables switching. Closing the dashboard keeps the notification-area app running. Choose **Exit** in the notification area to close it and restore its routing changes.

See [USER_GUIDE.md](USER_GUIDE.md) for mode selection, test destinations, proxy behavior, and recovery. The [NETSWITCH-004 Stable 1.0 report](NETSWITCH-004_REPORT.md) documents the proxy-aware `InterfaceMetric` fix, live end-to-end FlClash verification, and Stable release delivery. Previous history is preserved in [TEST_REPORT.md](TEST_REPORT.md) (RC2) and [NETSWITCH-003_REPORT.md](NETSWITCH-003_REPORT.md).

## Source and build

Use the .NET 10 SDK on Windows. The source has no third-party package dependencies.

```powershell
dotnet run --project Tests -c Release
dotnet run --project WindowsTests -c Release
dotnet publish App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none -p:DebugSymbols=false -o artifacts/release
```

- `App` contains the Windows UI, discovery, network probes, and native route integration.
- `Core` contains the quality engine, selection policy, and route transaction and recovery logic.
- `Tests` contains the dependency-free automated acceptance checks. Route mutations run on an in-memory routing table.
- `WindowsTests` checks Windows loopback sockets and the actual forms. It uses no elevation and does not change Windows routes or startup settings.

For a read-only native diagnostic against the default or a custom settings JSON file:

```powershell
Start-Process .\artifacts\release\NetSwitch.exe -ArgumentList '--diagnose','C:\Temp\netswitch-diagnostic.json' -Wait
```

Choose an existing destination directory. The diagnostic can include local IP addresses and interface identifiers. Review it before sharing.

For a non-elevated 30-minute run of the dashboard, tray and monitoring loop, close any active NetSwitch instance first. For example:

```powershell
Start-Process .\artifacts\release\NetSwitch.exe -ArgumentList '--soak','C:\Temp\netswitch-soak.json','1800' -Wait
```

The soak test uses built-in defaults, leaves live routes and application preferences alone, and reports performance and completion as JSON.
