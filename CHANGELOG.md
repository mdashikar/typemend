# Changelog

All notable changes are listed here. The format follows [Keep a Changelog](https://keepachangelog.com), and versions follow [Semantic Versioning](https://semver.org).

## [Unreleased]

### Fixed
- macOS: live checking now works in Slack, Discord, WhatsApp, Teams and other Electron apps, and in Chrome, Edge, Brave and Opera. Typemend asks these apps to expose their text boxes, recognises their message boxes, and reads text that isn't offered the usual way.
- macOS: after an update, the Accessibility permission could look switched on but no longer work. Settings now explains this, and **Fix the Accessibility permission** clears the old entry and asks again. Typemend says when it starts working.
- macOS: the log notes, once per app, why a text box couldn't be read (element roles only, never your text).

### Changed
- Builds: the Mac versions are built on an Intel Mac runner, so runs no longer show as failed when GitHub has no Apple-silicon Mac free.

## [0.10.1] - 2026-12-26

### Changed
- **No more terminal step.** On first start, Typemend downloads its grammar engine (LanguageTool and a private Java runtime) itself and shows the progress. If you skip it, checking text offers an **Install it now** button.
- `Typemend --setup` installs the grammar engine without the window, for scripts and remote help.

### Fixed
- macOS: the built-in `/usr/bin/java` placeholder is no longer mistaken for a real Java.
- Linux: settings and the grammar engine no longer land in the current folder when `~/.config` or `~/.local/share` doesn't exist yet.
- The build falls back to an Intel Mac when GitHub has no Apple-silicon Mac free.

## [0.10.0] - 2026-12-26

First open-source release.

### Added
- macOS and Linux app (Avalonia), alongside the Windows app. Linux works on X11 and, with a `Typemend --check` shortcut, on Wayland.
- Live checking: an issue badge on the text box and the corrected sentence just above it. **Tab** applies it.
- Sentence prediction from an AI model. **Tab** accepts it.
- AI grammar fixes and rewrites (politer, shorter, more formal, more casual) with Ollama, LM Studio, Claude, OpenAI, Gemini, OpenRouter, Groq or any OpenAI-compatible server.
- Hotkey mode: select text, press **Ctrl+Alt+G** (**Control+Option+G** on a Mac), review and replace.
- Builds for Windows, macOS (Apple silicon and Intel) and Linux (tar.gz and AppImage) on GitHub Actions.

### Changed
- Renamed from GrammarFix. Settings, the LanguageTool install and the startup entry move over automatically on Windows.

### Fixed
- When the AI and LanguageTool fix neighbouring words, the AI's fix wins, so fixes no longer clash.
- Markup from small AI models no longer leaks into suggestions.
- Tab now works in a text box that already had focus when Typemend started (Linux).

[0.10.1]: https://github.com/mdashikar/typemend/releases/tag/v0.10.1
[0.10.0]: https://github.com/mdashikar/typemend/releases/tag/v0.10.0
