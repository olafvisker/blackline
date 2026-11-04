# BLACKLINE

![BLACKLINE](docs/banner.png)

A realistic FPV drone simulator made in Godot 4.7 (C#). Fly a 5" freestyle quad, a 75 mm whoop, or a hawk, alone or with friends.

## Play

Download `blackline.zip` from [Releases](https://github.com/olafvisker/blackline/releases), unzip it and run `BLACKLINE.exe`. Keep the `data_BLACKLINE_windows_x86_64` folder next to the exe.

- **Controllers:** radio over USB (EdgeTX/OpenTX joystick, calibrate with F2), gamepad or keyboard.
- **Flight modes:** acro, angle and airmode, with Betaflight-style rates and PID tuning in the menu.
- **Maps:** Training Grounds (race course) and Construction Park (generated from a seed).
- **Hawk:** throttle flaps, roll banks, push to dive, disarm to fold your wings and dive bomb. Nearby flocks join you.
- **Multiplayer:** PLAY → HOST or JOIN by IP. The host needs UDP port 24680 reachable (port forward, or Tailscale / ZeroTier).

Keys: R arm · C camera · F reset in place · Backspace reset · F4 help · Esc menu.

## Build

Open the project in Godot 4.7 .NET, or run `dotnet build` and export the "Windows Desktop" preset.
