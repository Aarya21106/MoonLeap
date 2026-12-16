## What changed and why

<!-- Describe the change and the problem it solves. Link the issue it closes, for example "Closes #123". -->

## How it was tested

<!-- Tick what you ran and add anything you checked by hand. -->

- [ ] `dotnet build MoonLeap.slnx -c Release` builds without warnings
- [ ] `dotnet test tests/MoonLeap.Core.Tests/MoonLeap.Core.Tests.csproj -c Release` passes
- [ ] Added or updated tests for the changed behavior
- [ ] Tried the change in the running app (hold Ctrl+Win, or `MoonLeap.TrayHost --say "..." --dry`)

## Checklist

- [ ] The pull request does one thing; unrelated changes are left out.
- [ ] **Command or matching changes:** added utterances to `tests/MoonLeap.Core.Tests/Data/utterances.tsv`, and the accuracy test still passes.
- [ ] **Anything that acts on the PC (close, force close, send):** it asks first when the action is destructive, and `SafetyTests` cover it.
- [ ] **Performance-sensitive code (hotkey hook, idle loop, notch):** idle CPU is still about 0 and nothing is loaded before the first key press.
- [ ] Updated the README or `docs/` if user-visible behavior changed.

## Screenshots

<!-- For notch or settings changes, add before and after screenshots (`tools/MoonLeap.UiPreview`, `MoonLeap.Settings.exe --screenshots`). Delete this section otherwise. -->
