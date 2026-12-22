# Building CodeTime for macOS

Use a Mac with full Xcode including the macOS 26 SDK or newer and Swift 6. The app deployment target is macOS 15. No third-party packages are needed. Run commands from the repository root.

## Development

Open `macOS/CodeTime.xcodeproj`, select the CodeTime scheme and choose My Mac. The app target embeds CodeTimeWidget. The default local signing settings need no team ID. The development build uses the same data location as the installed app. Back up your history and quit the installed copy before running another build.

## Isolated checks

```sh
bash macOS/Tests/run.sh
```

The tests use temporary directories for data and settings. GitHub Actions runs them and the packaging script for every pull request. Optionally pass the path to a nonempty stopped SQLite backup as the first argument to test migration on a copy.

## Universal release

```sh
bash macOS/Packaging/dmg.sh
```

The script uses `/Applications/Xcode.app/Contents/Developer` by default. Override DEVELOPER_DIR if necessary. It builds arm64 and x86_64 binaries for both targets, verifies local signatures, scans the bundle for user files and local paths, creates a compressed disk image and verifies it. The resulting `dist/CodeTime-1.7-Universal.dmg` is locally signed at the app level. No Apple notarization is performed. Move an existing DMG aside before rebuilding the same version.

## Preparing a release

1. Set matching short versions and build numbers in both Info.plist files. Update the changelog.
2. Run the tests and packaging script. Verify widget start/stop, wake, unlock and login on a test account.
3. Create a tag such as `v1.7.1` on the intended release commit. Attach the DMG and SHA-256 checksum to the corresponding GitHub Release. Use release notes for the changes shown in the update checker.
4. The manual update check reads the latest public release in `adremzhy/CodeTime`. Forks should adjust PublicLinks in `macOS/App/About.swift` before distribution. It never installs remote code.
