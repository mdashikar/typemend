# GrammarFix

A small Windows tray app that fixes grammar and spelling in **any** app: WhatsApp desktop,
Messenger or Gmail in Chrome/Edge, Word, Outlook, Notepad, and so on.

Select text (or just click into a chat box), press **Ctrl+Alt+G**, and a card pops up next to the
text with the fixes. Press **Enter** to put the corrected text back, or **Esc** to close.

The grammar check runs **on your PC** with [LanguageTool](https://languagetool.org). Nothing is sent
anywhere unless you click **Rewrite**, which sends just that text to Claude (optional, needs an API key).

This is milestone M2 of the build plan: hotkey mode. Live underlines while you type come later.

## Install (once)

1. Unzip `GrammarFix-win-x64.zip` somewhere permanent, for example `C:\Users\<you>\Apps\GrammarFix`.
2. Open PowerShell in that folder and run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Install-LanguageTool.ps1
   ```

   It downloads LanguageTool (about 250 MB) and a private Java runtime (about 50 MB) into
   `%LOCALAPPDATA%\GrammarFix`. No admin rights needed.
3. Double-click `GrammarFix.exe`. A green tick icon appears in the tray (you may need to click the `^` arrow).
   The first check after starting takes 5 to 10 seconds while LanguageTool warms up; after that it is fast.

Windows SmartScreen may warn because the exe is not signed: click **More info → Run anyway**.

## Use

| You do | What happens |
|---|---|
| Select text, press **Ctrl+Alt+G** | Card shows the text with changes marked (red = removed, green = added) and one line per issue |
| Nothing selected, press **Ctrl+Alt+G** | It checks the whole text box you are typing in (turn this off in Settings) |
| Untick an issue, or pick another suggestion | The preview updates |
| **Enter** / **Replace** | Corrected text replaces your selection in the original app |
| **Copy** | Corrected text goes to the clipboard |
| **Rewrite ▾** | Claude rewrites it: fix, more polite, shorter, more formal, more casual |
| **Esc** or click elsewhere | Close without changes (Ctrl+Z in the app also undoes a Replace) |

Right-click the tray icon for **Settings**, **Pause** and **Quit**. In Settings you can change the hotkey,
language (auto-detect by default), your first language (helps catch false friends), picky mode, the Claude
key and model, and **Start with Windows**.

## How it works and what it touches

* **Hotkey:** registered with `RegisterHotKey`. There is no keyboard hook and no keystroke logging.
* **Reading the text:** it sends Ctrl+C to the app you were in and reads the clipboard, then puts your
  previous clipboard contents back.
* **Writing it back:** it switches back to that app and sends Ctrl+V, then restores your clipboard again.
  The temporary paste is kept out of Windows clipboard history (Win+V).
* **Checking:** `POST http://127.0.0.1:8081/v2/check` to the local LanguageTool server, which only listens on
  this PC. GrammarFix starts it when it launches and stops it when you quit.
* **Rewrites (optional):** only when you click Rewrite, only the selected text, to the Claude API
  (`claude-haiku-5-5` by default). The API key is stored encrypted with Windows DPAPI for your account.
* **Files:** settings and `log.txt` in `%APPDATA%\GrammarFix`; LanguageTool and Java in `%LOCALAPPDATA%\GrammarFix`.

## Known limits (MVP)

* Apps running **as administrator** can't receive the keys from a normal app (a Windows rule).
  Run GrammarFix as admin too if you need that.
* A few apps block Ctrl+C or Ctrl+V or use different shortcuts (terminals, some games). Use **Copy** and paste yourself.
* If you change focus while the card is open, Replace may not find the original box; the text is then left on the
  clipboard and a notice tells you.
* Mixed-language chats (for example English mixed with another language written in Latin letters) confuse
  LanguageTool's auto-detect. Set the language explicitly in Settings, or use **Rewrite → Fix grammar (AI)**.

## Build from source

Needs the .NET 8 SDK. On Windows: `dotnet publish src/GrammarFix -c Release -r win-x64` or run `./build.sh` in Git Bash.

```
src/GrammarFix.Core   platform-neutral: LanguageTool client, applying fixes, word diff, Claude rewrite
src/GrammarFix        Windows tray app: hotkey, clipboard bridge, suggestion card, settings
tests/                unit tests; set GRAMMARFIX_LT_URL=http://127.0.0.1:8081 to also run live LanguageTool tests
scripts/              Install-LanguageTool.ps1
```
