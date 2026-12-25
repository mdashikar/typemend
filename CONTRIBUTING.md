# Contributing to Fluentype

Thanks for helping! Bug reports, testing on your OS and pull requests are all welcome.

## Reporting a bug
Please include your OS and version, the app you were typing in, and the lines from `log.txt` around the problem.
The log never contains your text, but check before you paste it. Find it from the tray menu with **Open log folder**.

## Pull requests
* Keep changes focused, and add or update tests in `tests/Fluentype.Tests` for logic in `Fluentype.Core`.
* Run `dotnet test tests/Fluentype.Tests` before you push. CI builds Windows, macOS and Linux on every PR.
* Never log user text. Log lengths, counts and timings only.
* Platform code goes behind `IPlatform` (`src/Fluentype.Desktop/Platform`). Code that works on every OS goes in `Fluentype.Core`.

## Where help is most wanted
* Testing the macOS build, especially the window position of the badge and strip on Retina and multi-monitor setups.
* Wayland: a portal-based global shortcut (`org.freedesktop.portal.GlobalShortcuts`) instead of the `--check` workaround.
* Underlines under the wrong words in the text box itself (needs per-character bounds from the accessibility APIs).
* Moving the Windows app onto the shared Avalonia UI.
