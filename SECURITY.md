# Security policy

Typemend reads text from other apps and can paste into them, so security reports matter to us.

## Supported versions

Only the latest release gets fixes.

## Reporting a vulnerability

Please don't open a public issue. Report it privately through GitHub instead:
[Report a vulnerability](https://github.com/mdashikar/typemend/security/advisories/new).

Say what you found, how to reproduce it, and which OS and version you used. You'll get a reply within a week.

## What Typemend does with your text

* Grammar checks go to a LanguageTool server on your own computer (`127.0.0.1:8081`).
* Text goes to an AI provider only if you pick one. A local one (Ollama, LM Studio) keeps it on your computer.
* The log records lengths and counts, never your text. API keys are kept in the OS keychain.
