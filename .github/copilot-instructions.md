Read and follow [Pirate's contribution guide](../CONTRIBUTING.md) before editing or reviewing.
Read [Pirate style](../docs/contributing/style.md) and the linked guides for the affected behavior.
Review the diff locally. Use GitHub Actions in the PR for builds, tests and linting.
Only run those tools or launch the game locally when the author explicitly asks.
Report actual results, pending checks and anything you could not verify.

In reviews, prioritize reproducible regressions. Check server-side action validation, client synchronization,
prototype references, Ukrainian localization and relevant tests. For frequent events and update loops,
check [server work at idle and as entity counts grow](../docs/contributing/gameplay.md#продуктивність).
Explain how to reproduce each issue.
