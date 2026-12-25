# DesktopIsland — Engineering & Architecture Rules

## Stack & Targets
- **Framework:** .NET 8 (Windows, WPF), C# 12.
- **Audio & System:** NAudio (WASAPI Loopback + CoreAudio), Windows Runtime (SMTC), Win32 P/Invoke.
- **Design Aesthetic:** Retro-modern dark UI, themeable via `ResourceDictionary` tokens (Monokai / Catppuccin ready). Pixel-art assets MUST use `RenderOptions.BitmapScalingMode="NearestNeighbor"`.

## Non-Negotiable Architecture Rules
1. **Focus Discipline:** `IslandWindow` MUST run with `WS_EX_NOACTIVATE` by default so hovering or clicking media/HUD controls never steals focus from games or IDEs. Only `FocusController` may temporarily enable activation when a `TextBox` (Notes, Calendar Quick-Add, Pet Naming) receives focus, reverting immediately on blur/outside click.
2. **Fullscreen Edge-Tuck:** When a fullscreen app is detected on the target monitor, do NOT hide the window completely. Animate it into a 4–6px low-opacity strip tucked against the top edge with `WS_EX_TRANSPARENT` (click-through) enabled.
3. **Intentional Hover:** Apply a 150–200ms hover-in debounce and 300ms hover-out grace period to prevent accidental triggers when moving the cursor to browser tabs.
4. **Resource Budget:** Idle CPU < 1%, RAM < 80MB. Suspend WASAPI Loopback capture and visualizer timers whenever media is paused or audio output is silent.
5. **Security:** Never store Google OAuth tokens in plain text; encrypt locally using Windows DPAPI (`ProtectedData`).
6. **Modularity:** Each feature lives under `Modules/<FeatureName>/` with its own View and ViewModel. Do not dump business logic into `IslandWindow.xaml.cs`.

## Workflow
- Work strictly one phase at a time on a dedicated Git branch (`feat/phase-1-core-shell`, etc.).
- Before writing code for any phase, present a short file-level plan and wait for confirmation.
- Every phase must build cleanly with `dotnet build` and have zero unhandled Win32 or dispatcher exceptions.