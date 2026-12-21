# Palitra

**English** | [Русский](README.ru.md)

![C#](https://img.shields.io/badge/C%23-.NET_Framework_4.8-orange?style=flat-square) ![Windows](https://img.shields.io/badge/Windows-10%2F11_x64-blue?style=flat-square)

Palitra (Палитра) is a Windows utility for laptops with a single-zone CLEVO RGB keyboard. Choose a custom colour, build a palette or make the whole keyboard respond to each key press.

[Download Palitra.zip](https://github.com/Zvezdo444et/Palitra/releases/latest/download/Palitra.zip) · [Latest release](https://github.com/Zvezdo444et/Palitra/releases/latest)

![Palitra with a mint keyboard preview and the HEX and RGB controls](docs/palitra.png)

## Features

- **Colour picker** — enter HEX or RGB values, save swatches and choose one of four brightness levels.
- **Seven effects** — solid colour, breathing, rainbow, smooth transitions, colour steps, reactive flashes and fire.
- **Reactive lighting** — use one colour, random RGB or a separate set of favourites. Hold a key to keep its colour steady. Hold a second key to change the colour and release it to return to the first. The last release starts a 100–1000 ms fade.
- **System tray** — keep effects running in the background, start with Windows and restore the active profile after sleep.

## Installation and usage

1. Extract **Palitra.zip** to a permanent folder. Keep `Palitra.exe` and `InsydeDCHU.dll` together.
2. Run `Palitra.exe`. The interface is in Russian. Choose **Один цвет** (solid colour), enter `#32F7B5` and click **Применить** (Apply).
3. Try **Вспышка** (reactive flashes) and **Случайный RGB** (random RGB). Click **Применить** again. The keyboard stays dark until you press a key.
4. Closing the window hides it in the tray. Click the tray icon to reopen it. Right-click and select **Выйти** (Exit) to quit.

## Compatibility

Keyboard lighting control has been tested and confirmed on both laptops.

- **THUNDEROBOT 911S** with the V150RNJS-HL board running Windows 11 x64
- **THUNDEROBOT 911S Core XD**

Other hardware revisions may differ. The keyboard lights up as a single zone. White-only and per-key keyboards are unsupported.

Keep the manufacturer's keyboard driver installed. The release includes the original CLEVO-signed `InsydeDCHU.dll` as a fallback interface to the installed driver. Palitra checks its signature and SHA-256 digest before loading it. This third-party binary is separate from the source code.

For a read-only check, run `Palitra.exe --diagnose` or select **Проверить совместимость** in the tray. The report lists the board, driver interfaces and error codes. [Detailed compatibility notes in Russian](docs/compatibility.ru.md).

## Updates and privacy

Palitra checks the latest stable GitHub release in the background and caches successful checks for 24 hours. **Проверить обновления** checks immediately. A newer version opens on GitHub when you click its button. To upgrade, quit from the tray and replace both files in the same folder. Settings stay in `%LOCALAPPDATA%\Palette911S` for compatibility with earlier builds.

Reactive lighting tracks held keys in memory and ignores auto-repeat. The app does not record typed text or upload key events, hardware reports or colour profiles. The update request sends the application version to GitHub.

## Build from source

On Windows x64 with .NET Framework 4.8, run `.\build.ps1` in PowerShell. Use `.\build.ps1 -Test` to run the offline tests. The compiler builds `Palitra.exe` without the vendor DLL. For the optional hardware test, place the DLL from the release alongside the executable and run `.\build.ps1 -HardwareTest`. This test changes the keyboard lighting.
