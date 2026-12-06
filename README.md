# OpenGrid

A Linux desktop telemetry app for sim racing games. It aims to make use of games telemetry based features easily accesible without complicated installation steps and launch commands. 
Includes and launches shared memory bridge inside games proton prefix.

### Supported games:

- AC
- ACC
- AC Evo
- AC Rally
- Dirt Rally (limited data)
- Dirt Rally2 (limited data)

### Features:

- Launch game and connect to telemetry in one click
- Show live dashboards on the phone, tablet or host machine
- Record sessions, view and compare laps on the charts
- Basic bass shaker support
- Telemetry and Button LEDs for Moza wheels - tested with r9 + CS V2P
- Tray icon
- Color themes
- Few configuration options such as:
  - Automatically connect to the game's telemetry when started
  - Automatically record sessions
  - Automatically launch dashboards on preferred display
  - Set different haptic and LED presets per game and car

### Screenshots

<img src="screenshots/home-page.png" alt="drawing" width="600"/>
<img src="screenshots/session-details.png" alt="drawing" width="600"/>
<img src="screenshots/preset-led.png" alt="drawing" width="600"/>
<img src="screenshots/dash.png" alt="drawing" width="600"/>

## Architecture

Built with [Avalonia UI](https://avaloniaui.net/) (.NET)

Follows the **MVVM pattern** using `CommunityToolkit.Mvvm` with dependency injection.
Dashboards are built with html and served via http, live data sent via websockets. 
Sessions are saved in to SQLite database.

## Getting Started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Avalonia UI](https://docs.avaloniaui.net/docs/get-started/)

### Build & Run

```bash
cd src
dotnet restore
dotnet build
dotnet run --project OpenGrid
```

The build automatically publishes `OpenGridBridge` as a single-file Win-x64 executable alongside the main output.

## Contributing

You are welcome to open PRs against `develop` branch. Please make sure your code is tested and consistent with the existing architecture and style. 
AI-assisted contributions are allowed as long as the code is good quality and 100% reviewed by human who understands it.

Feel free to open issues for any feature requests or bugs.

## TODO

- Map more data
- Support and test more games
- Improve session analysis screen
- Support more devices
- Add more haptic and LED effects
- much more!
