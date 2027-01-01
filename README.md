# NUT Client for Windows

Shuts a Windows PC down in time when the power fails, using a UPS that is attached to a
[Network UPS Tools](https://networkupstools.org/) server.

- **Service** (`NutClient`): connects to the NUT server at boot, before anybody signs in, and makes all shutdown decisions.
- **Tray app**: shows the UPS data, notifications and an always-on-top countdown during a power failure, and edits the settings.

Windows 10 1809 or later on x64, x86 and ARM64. German and English.

![Overview with battery charge, runtime, load and voltages](docs/screenshots/overview.png)

During a power failure, this card stays on top of all windows:

![Card with the countdown to the shutdown](docs/screenshots/power-failure.png)

<details>
<summary>Settings</summary>

![Settings for the connection to the NUT server](docs/screenshots/settings.png)

</details>

## Installation

Download the installer from the [releases](https://github.com/hanborns/windows-nut-client/releases).
It is not signed yet, so Windows SmartScreen may show a warning.
For a first try, switch on *Test mode* in the settings: the PC then only logs the shutdown.

Every release after 0.1.0 can be checked for its origin: `gh attestation verify NutClient-VERSION-setup.exe --repo hanborns/windows-nut-client`

## When the PC shuts down

| Mode | Shutdown |
|---|---|
| Immediately | after a few seconds on battery |
| Fixed delay | a set time after the power failure, cancelled when the power returns |
| On FSD | when the NUT server orders it |
| Before / after FSD | before the *estimated* FSD, or a set time after the real one |

In every mode the PC also shuts down on FSD, on a low battery, and when the server stays unreachable while on battery.
In the FSD modes a low battery first gives the server 15 seconds to send the FSD.

An offset *after* FSD is risky: the primary waits only `HOSTSYNC` (default 15 s) before it may switch off the UPS.
Programs are closed forcibly, because a dialog about unsaved work must not hold up the shutdown.

### Laptops

In *Laptop mode* a PC with its own battery only warns about a power failure and never shuts down, not even on FSD.
It reads the UPS data without logging in, so the primary does not wait for it. User name and password are not needed then.
A lost connection is only reported during a power failure, so the client stays quiet on the road.

With *Shut down despite the built-in battery* the laptop shuts down as described above. This includes a connection that drops
during a power failure, for example because you take the laptop with you.

## Windows event log

The service writes every event to *Windows Logs > Application* with the source `NutClient`, e.g. for monitoring tools:

| ID | Level | Event |
|---|---|---|
| 100 | Information | Service started |
| 101 | Information | Settings changed |
| 200 | Warning | Power failure, running on UPS power |
| 201 | Information | Mains power is back |
| 202 | Warning | UPS battery low |
| 203 | Warning | The NUT server ordered the shutdown (FSD) |
| 204 | Warning | UPS battery should be replaced |
| 300 | Warning | Connection to the UPS lost |
| 301 | Information | Connection to the UPS restored |
| 302 | Warning | User name or password rejected |
| 400 | Warning | Windows is being shut down |
| 401 | Warning | Test mode: Windows would be shut down now |
| 402 | Error | Windows could not be shut down |

ID 0 is used for starting and stopping the service and for internal errors.

## NUT server

Add a user to `upsd.users`, and let `upsd` listen on the network (`LISTEN` in `upsd.conf`):

```ini
[windows]
    password = secret
    upsmon secondary
```

## Development

`.\build.ps1` tests, publishes and creates `artifacts\NutClient-VERSION-setup.exe`. It needs the .NET 10 SDK and Inno Setup 6.

Trying it without a UPS and without any risk of a shutdown:

```powershell
dotnet run --project tools/FakeUps -- 13493 ups.txt      # ups.txt: lines such as "ups.status: OB LB"
dotnet run --project src/NutClient.Service -- --no-shutdown --pipe NutClient.Dev --data .\artifacts\dev
dotnet run --project src/NutClient.App -- --pipe NutClient.Dev
```

### Publishing a release

1. Raise `Version` in `Directory.Build.props` and describe the changes in `CHANGELOG.md`; that section becomes the release notes.
2. Commit, push and wait until the build of `main` is green. Version tags are protected and cannot be moved afterwards.
3. `git tag v0.2.0` and `git push origin v0.2.0`, with the same version.

GitHub Actions then tests, builds the installer and publishes it as a release. There is no release if CodeQL finds a serious
security problem, a NuGet package has a known serious vulnerability, or Microsoft Defender detects something in the result. The release notes link to a VirusTotal report,
which does not block anything. Forks need their own `VT_API_KEY` secret for it. Every push to `main` is built as well;
its installer is attached to the workflow run.

### Adding a language

1. Copy `src/NutClient.App/Strings/en-US` to e.g. `fr-FR` and translate `Resources.resw`. The app picks it by the Windows language.
2. Add the language to `[Languages]` and `[CustomMessages]` in `installer/NutClient.iss`, and translate `installer/license-intro.en.txt`.

The tests check that every language contains all texts and placeholders.

### Several UPSes

The configuration (`%ProgramData%\NutClient\config.json`) holds a list of UPSes with `PowerValue`, and `MinSupplies` like upsmon.
The service supports this already; the settings page edits only the first UPS so far.

## License

Copyright 2026 [Hanno Borns](https://github.com/hanborns). Licensed under the [Apache License 2.0](LICENSE); keep the [NOTICE](NOTICE) file when you pass it on.

The program is provided "as is", without warranty, and liability is excluded as far as the law permits (sections 7 and 8).
It shuts PCs down and closes programs forcibly: test your setup, keep backups, and do not rely on it where a failure could endanger people.

The installer also contains Microsoft components (.NET, Windows App SDK) under their own terms; see `THIRD-PARTY-NOTICES.txt` in the installation folder.
This project is not affiliated with the Network UPS Tools project.
