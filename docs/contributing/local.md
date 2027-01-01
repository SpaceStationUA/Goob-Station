# Необов’язкове локальне відтворення

Для PR достатньо [перевірок GitHub Actions](testing.md). Цей довідник призначений для авторів, які хочуть
відтворити конкретний збій на власному комп’ютері. **Агент використовує ці команди лише на пряме прохання автора.**
Виберіть одну потрібну перевірку. Збирати всю гру чи запускати всі тести для кожної зміни немає потреби.

## Підготовка

Використовуйте Git і .NET SDK за [global.json](../../global.json). Відкривайте `SpaceStation14.slnx` у корені
репозиторію. Команди нижче розраховані на PowerShell, Bash і zsh з кореня репозиторію. Для Python у Windows
замість `python3` використовуйте `py -3`, якщо встановлено стандартний засіб запуску.

Сервер Pirate використовує форк `SpaceStationUA/RobustToolbox`. Після переходу зі стандартного рушія
виконайте `git submodule sync --recursive`, щоб Git оновив адресу форку. Потім у наявній або свіжій
копії виконайте `git submodule update --init --recursive` для завантаження закріпленого коміту.
Під час оновлення Goob зберігайте ревізію Pirate. Для цілеспрямованого оновлення рушія звірте
[перевірку ревізії](../../.github/workflows/no-submodule-update.yml) та версію клієнта в `MSBuild/Robust.Engine.Version.props` рушія.
Якщо маєте власні Git-хуки, врахуйте, що `RUN_THIS.py` і проєкт `BuildChecker` можуть їх
[замінити](../../BuildChecker/git_helper.py). Не комітьте зміну версії підмодуля.

## Конкретний тест

Виберіть потрібний проєкт і замініть назву після `~` на назву свого класу або методу.
Перевірте кількість виконаних тестів. Нуль знайдених тестів означає, що слід звірити фільтр і проєкт.
Навіть один інтеграційний тест може вимагати тривалої збірки.

```text
dotnet test Content.Tests/Content.Tests.csproj -c DebugOpt --filter "FullyQualifiedName~PirateVoteRulesTest"
dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c DebugOpt --filter "FullyQualifiedName~CrayonHandStatusTest" -- NUnit.MapWarningTo=Failed
```

Якщо потрібно відтворити лише етап компіляції тестів, виконайте
`dotnet build Content.IntegrationTests/Content.IntegrationTests.csproj -c DebugOpt`.
Не додавайте `--no-build`, якщо змінювали вихідний код або конфігурацію збірки.

## Окремі перевірки контенту

- Для прототипів і полів серіалізації виконайте
  `dotnet run --project Content.YAMLLinter/Content.YAMLLinter.csproj -c Release`.
- Для рендера конкретної мапи замініть `Dev` на ID прототипу `gameMap` у команді
  `dotnet run --project Content.MapRenderer/Content.MapRenderer.csproj -c Release -- Dev`.
  Звірте назву фактично обробленої мапи та перегляньте зображення.
- Для RSI потрібні Python 3.10+, Pillow і jsonschema. Виконайте
  `python3 .github/Schemas/_Pirate/validate_rsis.py Resources/`. Для меншого обсягу підставте каталог,
  у якому лежать папки `.rsi`.
- Для звуку потрібні ffmpeg, ffprobe й oggenc. Виконайте
  `python3 Tools/audio_optimize.py --changed --base origin/master` з відповідною гілкою Pirate.
  Нові аудіофайли мають бути в індексі або коміті, інакше Git їх не покаже.

## Перевірка у грі

У першому терміналі запустіть `dotnet run --project Content.Pirate.Server`.
Після старту сервера у другому виконайте `dotnet run --project Content.Pirate.Client` та підключіться
до локального сервера. Виконайте сценарій з PR, запишіть фактичний результат і перевірте обидва журнали.
Для візуальних змін зафіксуйте потрібний стан інтерфейсу чи мапи без особистих даних.
