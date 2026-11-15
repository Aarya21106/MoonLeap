# Changelog

All notable changes are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- Hold Ctrl+Win to talk: open, launch, close, quit and force-close (with a question first) apps by voice.
- Windows settings and tools shortcuts ("open power plan", "open device manager", ...).
- Chrome search ("search Chrome for ...").
- WhatsApp: open a chat, send a message after a spoken or typed yes, search.
- Local speech recognition with NVIDIA Parakeet models through sherpa-onnx, loaded on first use and unloaded when idle.
- The notch: a native pill at the top of the screen that shows what Daxon heard and did.
- A separate WPF settings app with light and dark themes.
- Install and uninstall speech models from Settings → Speech: checksum-verified download with progress and cancel, kept in `%LOCALAPPDATA%\Daxon\models`. With no model installed, Daxon says so in the notch and opens that page. A newly installed or chosen model is used without restarting.
- Learning from use: remembers confirmed aliases and prefers apps you open often when a name is misheard.
- Continuous integration (build, tests, Native AOT publish), CodeQL, and a tag-triggered release workflow.
