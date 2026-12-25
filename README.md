# GrammarFix

A small Windows tray app that fixes grammar and spelling in **any** app: WhatsApp desktop,
Messenger or Gmail in Chrome/Edge, Word, Outlook, Notepad, and so on.

Select text (or just click into a chat box), press **Ctrl+Alt+G**, and a card pops up next to the
text with the fixes. Press **Enter** to put the corrected text back, or **Esc** to close.

The grammar check runs **on your PC** with [LanguageTool](https://languagetool.org). Nothing is sent
anywhere unless you click **Rewrite**, which sends just that text to Claude (optional, needs an API key).

**Live checking (since 0.2):** while you type, a small round badge sits at the bottom-right corner of the
box. Red with a number means issues were found; green tick means it looks fine. Click the badge to open
the same card with the fixes. Turn it off from the tray menu (**Live checking**) or in Settings.
Underlines directly under the words come later.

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
| Type in a chat box and pause | After about a second the badge shows the issue count; click it for the fixes |
| A suggestion strip appears above the box | It shows your message with the fixes in green. Press **Tab** to apply them all (0.7) |
| Select text, press **Ctrl+Alt+G** | Card shows the text with changes marked (red = removed, green = added) and one line per issue |
| Nothing selected, press **Ctrl+Alt+G** | It checks the whole text box you are typing in (turn this off in Settings) |
| Untick an issue, or pick another suggestion | The preview updates |
| **Enter** / **Replace** | Corrected text replaces your selection in the original app |
| **Copy** | Corrected text goes to the clipboard |
| **Rewrite ▾** | Your AI provider rewrites it: fix, more polite, shorter, more formal, more casual |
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
* **Live checking:** about twice a second it asks Windows UI Automation which box has focus. If it is an
  editable text box (not a password field, not an app on the "never live-check" list), it reads that box's
  text and checks it about 800 ms after you stop typing. Clicking the badge selects the box's text (Ctrl+A)
  and copies it the same way as the hotkey, so Replace swaps the whole message.
* **Tab to apply:** Tab is registered as a hotkey only while the suggestion strip is showing, and released as
  soon as you type again or leave the box. Pressing it selects the box's text, re-checks it and pastes the fixed version.
* **Checking:** `POST http://127.0.0.1:8081/v2/check` to the local LanguageTool server, which only listens on
  this PC. GrammarFix starts it when it launches and stops it when you quit.
* **AI (optional, 0.8):** pick a provider in Settings: a free local model through **Ollama** or **LM Studio**
  (nothing leaves the PC), or an API key for **Claude**, **OpenAI**, **Google Gemini**, **OpenRouter**, **Groq**
  or any other OpenAI-compatible server. The AI is used for:
  * **AI grammar check:** after LanguageTool, the AI corrects the text too, and any extra fixes it finds are added
    to the list (marked "AI suggestion"). Choose when: off, only in the card (default), or also while typing
    (badge and Tab strip; with a cloud provider this sends your text each time you pause).
  * **Rewrite** (polite, shorter, formal, casual).
  * **Line prediction (0.9):** when your message has no mistakes and you pause mid-sentence, the strip shows
    a guess at the next few words in blue italics. Press **Tab** to add them. Turn it off in Settings.
  Chat subscriptions such as Claude Pro or ChatGPT Plus don't include API access; cloud providers need an API key.
  The key is stored encrypted with Windows DPAPI for your account. Use **Test** in Settings to check it works.
* **Files:** settings and `log.txt` in `%APPDATA%\GrammarFix`; LanguageTool and Java in `%LOCALAPPDATA%\GrammarFix`.

## Known limits (MVP)

* Apps running **as administrator** can't receive the keys from a normal app (a Windows rule).
  Run GrammarFix as admin too if you need that.
* A few apps block Ctrl+C or Ctrl+V or use different shortcuts (terminals, some games). Use **Copy** and paste yourself.
* If you change focus while the card is open, Replace may not find the original box; the text is then left on the
  clipboard and a notice tells you.
* Mixed-language chats (for example English mixed with another language written in Latin letters) confuse
  LanguageTool's auto-detect. Set the language explicitly in Settings, or use **Rewrite → Fix grammar (AI)**.

* "Your first language" only offers languages LanguageTool supports. It has no Bengali, Hindi or Urdu module,
  and if an unsupported code is set it is now ignored instead of breaking every check (0.1 bug).
* Language auto-detect is unreliable on short chat messages, so unless a message is long and clearly in
  another language, GrammarFix checks it as English (the variant set in Settings). (0.3)
* WhatsApp desktop hides its message box from UI Automation, so since 0.6 GrammarFix also listens for
  focus events and asks the older MSAA interface about the focused box (the same route Grammarly uses).
* Live checking needs the app to expose its text box to UI Automation or MSAA. WhatsApp desktop, Chrome, Edge and Opera do, including rich editors such as Gmail compose and Messenger (0.4).
  Where it doesn't, the hotkey still works.

## Build from source

Needs the .NET 8 SDK. On Windows: `dotnet publish src/GrammarFix -c Release -r win-x64` or run `./build.sh` in Git Bash.

```
src/GrammarFix.Core   platform-neutral: LanguageTool client, applying fixes, word diff, AI providers (Claude SDK, OpenAI-compatible)
src/GrammarFix        Windows tray app: hotkey, live badge (UI Automation), clipboard bridge, suggestion card, settings
tests/                unit tests; set GRAMMARFIX_LT_URL=http://127.0.0.1:8081 to also run live LanguageTool tests
scripts/              Install-LanguageTool.ps1
```
