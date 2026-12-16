# Security policy

MoonLeap listens to your microphone while you hold a hotkey (the microphone stays open for about three seconds afterwards and while a yes/no question is waiting, so a quick reply is not clipped; only the last 0.3 s before a press is kept, in memory, and nothing is transcribed unless the hotkey is held), installs a global keyboard hook, and can close apps and send WhatsApp messages on your behalf, so security reports are taken seriously. Thank you for reporting problems responsibly.

## Supported versions

| Version | Supported |
| --- | --- |
| The latest release and `main` | ✅ Security fixes go into the next release |
| Anything older | ❌ Please update before reporting |

Fixes are released as a new version rather than patched into old ones, so please update to the [latest release](https://github.com/Cosmos-0118/MoonLeap/releases/latest) first.

## How to report a vulnerability

**Please do not open a public issue, pull request or discussion for a security problem.**

Report it privately through GitHub at [Security → Report a vulnerability](https://github.com/Cosmos-0118/MoonLeap/security/advisories/new). This keeps the report, the discussion and the fix in one private place.

Please include:

- The MoonLeap version (or commit) and how you got it (release ZIP or built from source).
- Your Windows version and build.
- What an attacker needs to start with (for example a standard account on the same PC, or a file they can place in `%APPDATA%\MoonLeap`) and what they gain.
- Steps to reproduce, and a proof of concept if you have one.

## What happens next

You can expect an acknowledgement within a few days. The report is confirmed or declined with a reason, a fix is prepared in private, and the advisory is published with the release that contains it. You are credited unless you prefer not to be.

## What is in scope

- MoonLeap sending audio, transcripts, contacts or app lists anywhere. By design nothing leaves the PC; the only network use is the model download you start in Settings.
- The model installer: accepting a download whose SHA-256 does not match, writing outside `%LOCALAPPDATA%\MoonLeap\models`, or removing anything other than a model folder.
- A spoken or typed command doing something it should not: closing or force-closing without asking, or sending a WhatsApp message without the confirmation step.
- The keyboard hook swallowing keys, or leaking keystrokes outside the hotkey chord logic.
- Tampering with the learned data files (`%APPDATA%\MoonLeap`, `%LOCALAPPDATA%\MoonLeap`) leading to code execution.
- The release package: a download that does not match `SHA256SUMS.txt` or its build attestation.

## Verifying a download

Each release carries `SHA256SUMS.txt`, which covers both the installer and the ZIP. Once the repository is public, each release also carries a build attestation that records which workflow run produced the files. GitHub does not store attestations for private personal repositories, so releases made while it is private have none.

```powershell
(Get-FileHash .\MoonLeap-<version>-setup.exe -Algorithm SHA256).Hash.ToLower()     # compare with SHA256SUMS.txt
gh attestation verify .\MoonLeap-<version>-setup.exe --repo Cosmos-0118/MoonLeap      # public releases only
```

The same commands work for `MoonLeap-<version>-win-x64.zip`.

## Hardening notes

- Speech recognition runs on the device with sherpa-onnx by default; no cloud service is called. If the user switches to the optional Cloud engine (Settings → Speech), each recording is sent to Groq, using the user's own API key, which is stored encrypted with Windows DPAPI (current account) in `%LOCALAPPDATA%\MoonLeap\cloud-key.bin` and never in `settings.json`.
- Models are downloaded only when you press Install, over HTTPS from the sherpa-onnx release, and used only if they match a SHA-256 pinned in the source.
- Local data stays under `%APPDATA%\MoonLeap` and `%LOCALAPPDATA%\MoonLeap`.
- Closing an app by force, and sending a WhatsApp message, both need a spoken or typed yes first.
- CI pins every GitHub Action to a commit SHA and runs CodeQL on every pull request and weekly.
