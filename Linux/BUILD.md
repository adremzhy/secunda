# Build CodeTime for Linux

## With Docker

Works on Linux, macOS (Intel and Apple silicon) and Windows with WSL. Only Docker is needed.

```bash
Linux/build.sh
```

The script runs the tests and puts two files into `Linux/`:

- `CodeTime-<version>-x86_64.AppImage`
- `codetime_<version>_amd64.deb`

The first run downloads the .NET SDK image and the libraries, about 1 GB. Later runs take a minute or two. The Docker image is called `codetime-build` and the library cache `codetime-packages`.

## Without Docker

On x86_64 or arm64 Linux install the .NET 10 SDK, `curl`, `squashfs-tools` and `dpkg`, then:

```bash
Linux/Packaging/package.sh
```

## Run from source

```bash
dotnet run --project Linux/CodeTime.csproj
```

```bash
dotnet run --project Shared/Tests/Tests.csproj
```

The first command starts the app on a Linux desktop. The second runs the tests on any system. Build output goes to `.build/dotnet`.

## Source

| Folder | Contents |
| --- | --- |
| `Shared/Core` | Sessions, calendar days, reports, SQLite, backups, settings, texts in three languages. No windows. |
| `Shared/App` | All windows, the panel and the tray, written with Avalonia. The same for Linux and the planned Windows version. |
| `Shared/Tests` | Tests of `Shared/Core` |
| `Linux/*.cs` | What only Linux has: idle time, shortcut, sleep and lock, notifications, autostart |
| `Linux/Packaging` | Dockerfile, package script, icons, desktop entry, licenses of the libraries |

The version number is in `Shared/Directory.Build.props`.
