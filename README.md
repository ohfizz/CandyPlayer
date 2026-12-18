# CandyPlayer

CandyPlayer is a local music player for Windows. It plays the files already on your computer. It does not copy or modify them, and it does not download or convert music from the internet.

![CandyPlayer home screen](docs/screenshot.png)

## Features

- **Library.** Import files or a folder. CandyPlayer indexes them and can rescan for new, changed, and missing tracks without creating duplicates. Browse by tracks, artists, albums, genres, and folders.
- **Search.** Find tracks, artists, albums, and playlists from the search box. `Ctrl+K` focuses it.
- **Playback.** Play, pause, seek, skip, shuffle, and repeat one track or the queue. Playback can resume from the saved position the next time the app opens.
- **Queue and playlists.** Build a queue, reorder it, and keep your own playlists.
- **Liked songs and history.** Mark tracks as liked and look back at what you recently played.
- **Home.** A dashboard of your real library: continue listening, counts, recently played, and recently added.
- **Now Playing.** The track, artwork, transport, and queue sit in their own column, and the layout tightens when the window gets narrower.
- **Equaliser.** A 10-band equaliser with presets, applied during playback.
- **Visualiser.** Bars, waveform, line, radial, curve, and pulse. The same signal drives the small visualiser on the playback bar and the one in Now Playing.
- **Mini player.** A small always-available window, with an option to keep it on top.
- **Output device.** Choose which Windows playback device CandyPlayer uses.
- **Hotkeys.** Media keys for play, pause, stop, next, and previous. Volume and mute use `Ctrl+Alt` with the arrow keys and `M`. Shortcuts can be changed in Settings.
- **Window.** Frameless window with a tray option, and an option to start with Windows.

## Formats

These formats are played directly:

- WAV
- MP3
- AAC and M4A
- WMA

FLAC, Ogg Vorbis, Opus, and ALAC can be opened when a decoder is available on the machine. They are not advertised as guaranteed formats.

## Run

CandyPlayer targets Windows and .NET 10.

```powershell
dotnet run --project src/CandyPlayer.Presentation/CandyPlayer.Presentation.csproj
```

The library database and settings are stored under `%LocalAppData%\CandyPlayer`. Deleting that folder resets the library index. It does not delete your music.

## Credits

- [NAudio](https://github.com/naudio/NAudio) (MIT) for playback
- [NLayer](https://github.com/naudio/NLayer) (MIT) as the MP3 fallback
- [NVorbis](https://github.com/NVorbis/NVorbis) (MIT) and [Concentus](https://github.com/lostromb/concentus) (BSD) for Vorbis and Opus
- [TagLibSharp](https://github.com/mono/taglib-sharp) (LGPL-2.1, used unmodified) for metadata
- SQLite through Microsoft.Data.Sqlite
- [Inter](https://rsms.me/inter/) (SIL Open Font License 1.1) for the interface typeface
