# AGENTS.md

This file provides guidance to the AI agent when working with code in this repository.

## Проект

Продукт — **Bare OS** (D-029), репозиторий — `OlehHavrilko/WindowsWizard`, ветка `main`; имя локального каталога `winoptimizer` историческое. .NET 10 (`net10.0`, Toolbox — `net10.0-windows`), движок `bareos` + YAML-каталог твиков + тонкая AME-обёртка. Документация и описания коммитов — на русском; коммиты — conventional (`feat(engine):`, `fix(catalog):`, `docs:`…).

`docs/` — источник истины. Любое изменение в `catalog/` и `Playbook/` требует записи в `docs/DECISIONS.md` (ADR) и `docs/CHANGELOG.md`. Архитектурные решения не принимать самостоятельно — при неоднозначности остановиться и спросить (см. роли в `.claude/agents/*.md`). Непроверенные утверждения помечать «требует проверки».

## Сборка и проверки

```
dotnet build -c Release
dotnet test -c Release --no-build
dotnet run -c Release --no-build --project src/BareOS.Cli -- validate --catalog catalog
```

- В `Directory.Build.props` для нетестовых проектов `TreatWarningsAsErrors` — предупреждения ломают сборку. CA1720, CA1861, CA1865, CA1826 сознательно понижены до suggestion в `.editorconfig` — не «исправлять» их.
- Каждое изменение системы обязано иметь `verify` и `revert` в том же PR; тесты и сборка проходят до коммита.
- Упаковка: `python tools/package.py --exe <bareos.exe> --toolbox <BareOS-Toolbox.exe> --out dist`; на Windows нужен `PYTHONUTF8=1` (как в CI).

## Формат .apbx и AME

- `.apbx` — **ZIP с ZipCrypto**, пароль `malte`, файлы в корне архива (не 7z: AME Beta 0.8.4 не открывает 7z, несмотря на свою документацию). Собирается из содержимого `Playbook/` + exe + `catalog/` в `Executables/`.
- `Playbook/options.txt` обязан существовать (пустой) — без него AME CLI падает с NullReferenceException.
- Плейбук — тонкая обёртка над движком (D-023): твики вызывать через `bareos`, декларативные действия AME минимальны.
- Динамические действия (`!cmd`, `!run`, `!powerShell`, `!taskKill`, `!appx`, `!systemPackage`) несовместимы с injection и ломают разбор playbook целиком; при `iso: true/only` действие по умолчанию пропускается на OOBE.

## Карточки каталога (catalog/*.yml)

- Схема — `record Tweak` в `src/BareOS.Core/Contracts.cs` (JSON-схема `catalog/tweak.schema.json` вторична). Неизвестный ключ YAML — ошибка валидации.
- В действии ровно одно из `registry` / `service` / `task`. Пути реестра в одинарных кавычках; DWord/QWord — десятичная строка, Binary — hex.
- Без измеримого `evidence` твик не принимается. Статус `proposed` — не проверен на ВМ, по умолчанию не применяется (включение через `--only`).
- Движок сам отклоняет запретный список: службы и пути реестра Defender / Hyper-V / WSL / виртуализации.
- Коды выхода `bareos`: 0 — успех, 1 — проблемы отчёта, 2 — ошибка использования/валидации/прав. `apply`/`revert` требуют администратора. Отключение UCPD — только флаг `--allow-ucpd-disable`.

## Безопасность (docs/SAFETY.md)

Никогда: удаление/отключение Defender и Windows Update (D-002, D-019), удаление Store/Xbox, правка BCD/WinRE, WinSxS, Driver Store, `takeown`/`icacls` на системные каталоги, удаление `!systemPackage`. VBS / Memory Integrity / mitigations CPU — только опции Lab, выключены по умолчанию (D-022). Службы — только allowlist с prior-state и записью в DECISIONS. Одноразовые команды вне `Executables/` запрещены. У AME нет штатного отката; удалённые Appx не восстанавливаются даже `revert`.

## Прочее

- Переводы строк — LF (`.gitattributes`).
- Прогон playbook — только на ВМ/снимке; целевая система Windows 11 26H2 Pro, сборка 26300, AME Wizard 0.8.4.
- Локальные особенности машины — в `AGENTS.local.md` (не коммитится).