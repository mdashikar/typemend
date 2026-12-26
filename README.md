<p align="center">
  <img src="assets/typemend.png" width="96" alt="Typemend logo">
</p>

<h1 align="center">Typemend</h1>

<p align="center">
  <b>Free, open-source grammar fixes, sentence predictions and AI rewrites in every app.</b><br>
  Runs on your own computer. Your text stays with you.
</p>

<p align="center">
  <a href="https://github.com/mdashikar/typemend/actions/workflows/build.yml"><img src="https://github.com/mdashikar/typemend/actions/workflows/build.yml/badge.svg" alt="Build"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-green.svg" alt="MIT license"></a>
  <img src="https://img.shields.io/badge/platforms-Windows%20%7C%20macOS%20%7C%20Linux-blue.svg" alt="Windows, macOS, Linux">
  <a href="../../releases"><img src="https://img.shields.io/github/v/release/mdashikar/typemend?include_prereleases&label=download" alt="Download"></a>
</p>

<p align="center">
  <img src="docs/demo.gif" width="800" alt="Typemend fixing a typo-filled chat message with Tab, finishing a sentence, and rewriting a message to sound more polite">
</p>

<p align="center">
  <a href="../../releases/latest"><b>Download</b></a> ·
  <a href="#install">Install</a> ·
  <a href="#use">How to use</a> ·
  <a href="#turn-on-the-ai-optional">AI setup</a> ·
  <a href="#troubleshooting">Troubleshooting</a> ·
  <a href="CONTRIBUTING.md">Contribute</a> ·
  <a href="CHANGELOG.md">Changelog</a>
</p>

<p align="center"><sub>Fix as you type, finish your sentence, rewrite in one click. <a href="docs/demo.mp4">Watch the MP4</a>.</sub></p>

## Why Typemend

| | |
|---|---|
| ✍️ **Works everywhere** | WhatsApp, Messenger, Slack, Gmail in the browser, Word, Notepad and the rest. |
| ⌨️ **Just press Tab** | The corrected sentence shows above the box. Tab applies it, or adds the predicted words. |
| 🔒 **Private by default** | Grammar checking runs locally with LanguageTool. The AI can be a local model too. |
| 🧠 **Bring any AI** | Ollama, LM Studio, Claude, OpenAI, Gemini, OpenRouter, Groq, or any OpenAI-compatible server. |
| 💸 **Free and open source** | MIT licensed, no account, no subscription. |

## Features

* **Grammar and spelling** from [LanguageTool](https://languagetool.org), running locally. Your text stays on your machine.
* **Live checking:** a badge on the text box shows how many issues it found. The corrected sentence appears just above the box, and **Tab** applies it.
* **AI fixes, rewrites and line prediction (optional):** use a free local model ([Ollama](https://ollama.com), LM Studio) or your own API key (Claude, OpenAI, Gemini, OpenRouter, Groq, or any OpenAI-compatible server). The AI catches mistakes LanguageTool misses, rewrites text to be politer, shorter, more formal or more casual, and suggests the rest of your sentence (**Tab** accepts it).
* **Hotkey mode:** select text anywhere, press **Ctrl+Alt+G** (**Control+Option+G** on a Mac), review the fixes and press **Enter**.

> Typemend isn't affiliated with Grammarly or LanguageTool GmbH.

## Install

Download the latest release for your system from the [Releases page](../../releases).

**Needs:** a 64-bit PC or Mac, about 1 GB of free memory and 500 MB of disk for the local LanguageTool server. A local AI model needs about 2 to 3 GB more (a GPU helps but isn't required).

<details open>
<summary><b>Windows 10 / 11</b></summary>

1. Unzip `Typemend-win-x64.zip` to a permanent folder, for example `Documents\Typemend`.
2. Start `Typemend.exe`. If SmartScreen warns about the unsigned app, click **More info**, then **Run anyway**.
3. The first time, Typemend downloads its grammar engine (about 300 MB, no admin rights needed) and shows the progress. That's it: its icon is in the system tray.

</details>

<details open>
<summary><b>macOS 11 or later</b></summary>

1. Unzip `Typemend-<version>-mac-arm64.zip` (Apple silicon: M1 and newer) or `-mac-x64.zip` (Intel) and drag **Typemend.app** to Applications.
2. Open Typemend. The app isn't notarized by Apple yet, so macOS blocks it the first time: open **System Settings > Privacy & Security**, scroll down and click **Open Anyway**. (On macOS 14 and older you can also right-click the app and choose **Open**.)
3. The first time, Typemend downloads its grammar engine (about 300 MB) and shows the progress.
4. When asked, turn on Typemend in **System Settings > Privacy & Security > Accessibility**, then quit and reopen it. Without this it can't read or fix text in other apps.

</details>

<details>
<summary><b>Linux (X11 or Wayland)</b></summary>

1. Download the AppImage (make it executable), or unpack `Typemend-<version>-linux-x64.tar.gz`.
2. Start `Typemend`. The first time, it downloads its grammar engine (about 300 MB) into `~/.local/share/Typemend` and shows the progress.
3. Click **Turn it on** in Settings to switch on desktop accessibility, then restart the apps you write in. Live checking reads text through AT-SPI.
4. **Wayland:** apps can't grab global keys there. Add a keyboard shortcut in your desktop settings that runs `Typemend --check`, and install `wtype` (or `ydotool`) so Typemend can copy and paste. On X11 everything works out of the box.

</details>

<sub>Prefer a terminal, or setting up many machines? `Typemend --setup` (macOS and Linux) or `Install-LanguageTool.ps1` (Windows) installs the grammar engine without the window.</sub>

## Use

| You do | What happens |
|---|---|
| Type and pause | The badge shows the issue count, and the corrected sentence appears above the box |
| Press **Tab** while the strip shows | The fixes are applied, or the predicted words are added |
| Select text and press the hotkey | A card shows each change (red is removed, green is added) |
| Press **Enter** / click **Replace** | The corrected text replaces your selection |
| Click **Rewrite ▾** | The AI rewrites the text: fix, politer, shorter, more formal, more casual |

Settings live in the tray menu, where you can pick the hotkey, the language, picky mode, the AI provider and model, and the apps where live checking stays off.

**Default hotkey:** **Ctrl+Alt+G** on Windows and Linux (X11), **Control+Option+G** on a Mac. On Wayland, bind `Typemend --check` to a shortcut in your desktop settings.

**Where it works:** chat apps (WhatsApp, Messenger, Slack, Discord, Telegram), browsers (Chrome, Edge, Firefox, Opera), Word, Notepad, mail apps and most other text boxes. **Where it doesn't:** password fields (skipped on purpose), terminals, and apps that hide their text from the accessibility API. There the hotkey still works on selected text.

### Turn on the AI (optional)

Grammar checking works without any AI. To add AI fixes, rewrites and sentence prediction:

1. **Free and local:** install [Ollama](https://ollama.com), then run `ollama pull llama3.2:3b` (about 2 GB; any model works, and a GPU makes it faster).
2. Open **Settings** from the tray menu, pick **Ollama (local, free)** as the AI provider and click **Test AI**.
3. Tick **Predict the rest of my sentence** if you want predictions, then click **Save**.

To use a cloud model instead, pick Claude, OpenAI, Gemini, OpenRouter or Groq and paste an API key. Chat subscriptions such as Claude Pro or ChatGPT Plus don't include API access.

### Troubleshooting

| Problem | Fix |
|---|---|
| No badge or strip appears | Check that **Check while I type** is on in Settings and the app isn't in the blocked list. On macOS, allow Accessibility; on Linux, click **Turn it on** in Settings and restart the app you type in. |
| "The grammar engine isn't installed yet" | Click **Install it now**. If the download keeps failing, check your internet connection or proxy, or run `Typemend --setup` in a terminal to see the error. |
| The hotkey does nothing | Another app may own it. Pick a different hotkey in Settings. On Wayland, bind `Typemend --check` to a shortcut instead. |
| Predictions are slow | Use a smaller local model, or a GPU. The first prediction after starting loads the model and takes longer. |
| Windows SmartScreen or macOS Gatekeeper blocks it | The builds aren't signed yet. Windows: **More info > Run anyway**. Mac: right-click the app and choose **Open**. |
| Something else | Open an [issue](../../issues) and attach `log.txt` from the settings folder. It holds lengths and counts only, never your text. |

<details>
<summary><b>Update or uninstall</b></summary>


**Update:** quit Typemend from the tray, replace the app with the new release and start it again. Your settings and the LanguageTool install are kept.

**Uninstall:** quit Typemend, delete the app, then delete its data folders:

| System | Folders |
|---|---|
| Windows | `%APPDATA%\Typemend` (settings) and `%LOCALAPPDATA%\Typemend` (LanguageTool). Untick **Start Typemend when I sign in to Windows** in Settings first. |
| macOS | `~/Library/Application Support/Typemend`, then remove Typemend from **Privacy & Security > Accessibility** |
| Linux | `~/.config/Typemend` (settings) and `~/.local/share/Typemend` (LanguageTool) |

</details>

## Privacy

* Grammar checks go to the LanguageTool server **on your computer** (`127.0.0.1:8081`).
* The AI only sees your text if you pick an AI provider. With Ollama or LM Studio it never leaves your computer. With a cloud provider, the text you check is sent to that provider.
* There's no keylogging. Typemend reads the focused text box through the OS accessibility API (UI Automation and MSAA on Windows, the Accessibility API on macOS, AT-SPI on Linux), and copies and pastes through the clipboard, which it restores afterwards. It skips password fields and the apps you block.
* Your API key goes in Windows DPAPI, the macOS Keychain or the Linux Secret Service.
* The log (`log.txt` in the settings folder) records lengths and counts, never your text.

## Build from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet test tests/Typemend.Tests                 # unit tests
dotnet run --project src/Typemend.Desktop        # macOS / Linux app
dotnet run --project src/Typemend                # Windows app (on Windows)
scripts/package-linux.sh x64                      # release builds; see also package-mac.sh, build-windows.sh
```

<details>
<summary><b>Project layout</b></summary>

| Folder | What's in it |
|---|---|
| `src/Typemend.Core` | Shared logic: the LanguageTool client, merging fixes, word diff, and the AI providers and prompts |
| `src/Typemend` | The Windows app (WinForms, UI Automation, MSAA for WebView2/Chromium apps) |
| `src/Typemend.Desktop` | The macOS and Linux app (Avalonia). `Platform/` holds the per-OS layers: macOS Accessibility and Carbon hotkeys, Linux X11/XTest and AT-SPI |
| `tests/Typemend.Tests` | xUnit tests. Set `TYPEMEND_LT_URL=http://127.0.0.1:8081` to also run them against a live LanguageTool |

</details>

## Roadmap

- [ ] Signed Windows builds and a notarized Mac app, so no security warnings on first start
- [ ] Underlines under the exact words in the text box
- [ ] Wayland global shortcut through the desktop portal
- [ ] More languages in the interface
- [ ] One shared interface for Windows, macOS and Linux

Ideas are welcome as [issues](../../issues/new/choose).

## Contributing

Bug reports, testing on your system and pull requests are all welcome. Start with [CONTRIBUTING.md](CONTRIBUTING.md), and look for issues labelled [good first issue](../../labels/good%20first%20issue). Everyone taking part follows the [code of conduct](CODE_OF_CONDUCT.md). Found a security problem? See [SECURITY.md](SECURITY.md).

If Typemend helps you, a ⭐ helps other people find it. To re-record the demo, see [docs/demo/](docs/demo/).

## Built with

[LanguageTool](https://languagetool.org) for grammar checking, [Avalonia](https://avaloniaui.net) for the macOS and Linux interface, [Tmds.DBus](https://github.com/tmds/Tmds.DBus) for Linux accessibility, and [Ollama](https://ollama.com) or any OpenAI-compatible server for the optional AI.

## License

[MIT](LICENSE). LanguageTool is LGPL-2.1 and is downloaded separately by the install scripts.
