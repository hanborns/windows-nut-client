# Changelog

The section of a version becomes its release notes on GitHub. A version without a section cannot be released.

## 0.2.0

### New
- Laptop mode for devices with their own battery: a power failure only triggers warnings and the overlay with the remaining runtime of the UPS, but never a shutdown, not even on FSD. The laptop then only reads the UPS data and does not log in, so the NUT server does not wait for it.
- *Shut down despite the built-in battery* makes a laptop shut down like any other PC.
- In laptop mode, a lost connection is only reported during a power failure, so there are no notifications on the road. It is still listed in the events.
- A laptop that only warns can hide the overlay; it returns when the UPS battery runs low or the server orders the shutdown.

Laptop mode is off by default. Existing installations behave as before.

## 0.1.3

### New
- The overview shows the current power next to the load. If the UPS does not measure watts, the app shows volt-amperes (VA), or a value calculated from the load and the nominal power, marked with "approx.".

## 0.1.2

### New
- Every event is now written to the Windows event log (*Windows Logs > Application*, source `NutClient`), with a readable text and a fixed ID per kind of event. Monitoring tools and scheduled tasks can react to them; the [README](https://github.com/hanborns/windows-nut-client#windows-event-log) lists the IDs.

### Changed
- "Mains power is back", "connection restored" and "settings changed" were missing in the Windows event log and are now included.
- The event log entries used the ID 0 and internal names such as `PowerLost ups None` before. Adjust filters that rely on them.

## 0.1.1

No changes to the program.

- First release that is checked with CodeQL, the NuGet audit and Microsoft Defender before publishing.
- The installer has a signed proof of origin and a VirusTotal report.

## 0.1.0

First release.

- Windows service that connects to a NUT server before anybody signs in and shuts the PC down in time: immediately, after a delay, on FSD, or before or after FSD.
- Tray app with status, all UPS values, event history, settings, notifications and an always-on-top countdown during a power failure.
- Test mode that only logs the shutdown.
- German and English; one installer for x64, x86 and ARM64.
