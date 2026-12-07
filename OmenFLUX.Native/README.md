# OmenFLUX V2 — Native Windows C# (.NET 8 WPF) Edition

A 100% pure native Windows rewrite of **OmenFLUX** built with **C# / .NET 8 WPF** and direct Win32 P/Invoke — **zero browser, zero Chromium/WebView2, zero Flask, and zero Python runtime**.

## What Changed vs. V1 (Python + Chromium App Mode)

- **Zero Browser Overhead**: The entire Cyber-Stealth Studio UI (photorealistic 4-zone HP OMEN 16 keyboard, circular HSV color wheel, 14-effect deck, harmonic palettes, and 20+ saved profiles vault) is rendered natively via DirectX-accelerated WPF.
- **Native Win32 Core**:
  - `Hardware/SharedMemoryLighting.cs` — `FourZoneLightingData` MMF + `OmenLightStudioMemoryMappedFileHelper` mutex.
  - `Hardware/OlsHandoverManager.cs` — `ntdll.NtSuspendProcess` / `NtResumeProcess` + thread resume sweep + late-boot watchdog.
  - `Hardware/WmiBiosLighting.cs` — Direct `root\wmi:hpqBIntM` (`hpqBIOSInt128`) cold-boot fallback.
  - `Effects/AnimationEngine.cs` — All 15 procedural effects (including exclusive **Apex Overdrive**), 1ms `winmm` timer, 125 Hz `GetAsyncKeyState` polling, Hermite transitions, and 100ms static power throttling.
  - `Services/SingleInstanceService.cs` — Win32 Named Mutex + Named Pipe activation (no localhost TCP server).
  - `Services/TrayService.cs` — Native Windows System Tray with dark cyber context menu.
- **100% Data Compatible**: Reads and writes your existing `%APPDATA%\OmenFLUX\config.json` and `%APPDATA%\OmenGlow\profiles\*.json` seamlessly.

## Requirements & Build (Windows 10 / 11 x64)

1. Install **.NET 8 SDK** (`https://dotnet.microsoft.com/download/dotnet/8.0`).
2. Run **`build.bat`** (or build via CLI / Visual Studio 2022):

```powershell
# Run directly in Debug
dotnet run --project OmenFLUX.Native\OmenFLUX.csproj

# Publish standalone single-file Release executable
dotnet publish OmenFLUX.Native\OmenFLUX.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o OmenFLUX.Native\publish
```

## CLI Flags

```powershell
OmenFLUX.exe --background
OmenFLUX.exe --take-control
OmenFLUX.exe --release
OmenFLUX.exe --profile "Apex Vanguard"
OmenFLUX.exe --set-colors "255,0,80" "0,200,255" "140,0,255" "0,255,170"
```
