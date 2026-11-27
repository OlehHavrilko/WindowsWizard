# Движок Bare OS

Консольный движок на .NET 10: читает карточки твиков, строит план, применяет, проверяет, откатывает изменения и сверяет дрейф после обновлений Windows. Решения: D-023, D-036, D-037, `EXECUTION-CONTRACT.md`, `REVERT.md`, `VERIFICATION.md`.

## Структура

| Путь | Что |
|---|---|
| `src/BareOS.Core/Contracts.cs` | контракты: `Tweak`, `Plan`, `Baseline`, `Report`, `IRegistryAccess`, `IServiceAccess`, `IRunStore`, `ITweakEngine` |
| `src/BareOS.Core/Engine/` | `TweakEngine`, `JsonRunStore`, `TweakCatalog` |
| `src/BareOS.Core/Windows/` | `RegistryAccess` (Microsoft.Win32.Registry), `ServiceAccess` (чтение из реестра, запись через `sc.exe config`); вне Windows бросают `PlatformNotSupportedException` |
| `src/BareOS.Cli/` | приложение `bareos` |
| `catalog/**/*.yml` | карточки твиков |

## Команды

```
bareos <plan|apply|verify|revert|drift|report|validate|measure|proof> [--catalog <dir>] [--data <dir>] [--only id,id] [--json]
```

- `--catalog` — каталог карточек, по умолчанию `./catalog`.
- `--data` — каталог прогонов, по умолчанию `%ProgramData%\BareOS\runs`.
- `--only` — только перечисленные id твиков (в т. ч. `proposed`; без `--only` применяются `accepted`/`verified`).
- `--json` — отчёт в JSON; иначе таблица «Статус / Твик / До / После / Ожидалось».
- `--reapply` — только для `drift`: переприменить возвращённое системой (требует администратора; флаг = явное подтверждение).
- `--oobe` — контекст первой загрузки (D-039): пользовательские цели `HKCU` переносятся в профиль по умолчанию `HKDU` (`TweakCatalog.ForDefaultUser`); на живой системе не используется. `bareos-run.cmd` добавляет флаг автоматически по `ImageState=IMAGE_STATE_UNDEPLOYABLE`.
- `plan` и `drift` только читают систему. `apply`, `revert` и `drift --reapply` требуют прав администратора (иначе код 2).
- `verify` проверяет карточки **и инварианты** (SAFETY §1, D-037); полная проверка инвариантов требует администратора — без прав Secure Boot/TPM/драйверы дают `unknown` (код 1).
- `report [--run id|latest]` — сохранённый отчёт прогона; `validate` — проверка каталога (CI); `measure`/`proof` — Proof Report (замер до/после, текст и HTML).

Код выхода: `0` — `Report.Ok`; `1` — есть проблемы (Failed, Mismatch, Conflict, Unknown…); `2` — ошибка использования, валидации карточек или прав.

## Drift Guard и инварианты

**Drift Guard (F-05, D-036).** `bareos drift` сверяет текущее состояние с манифестом последнего `apply` (записи `Applied`/`AlreadyApplied`): `Ok` — на месте, `Drifted` — система вернула значение (обновление Windows, стороннее ПО), `NotApplicable` — одноразовая очистка, apply не найден или после него был revert, `Unknown` — карточка удалена из каталога. Ничего не меняет; код 1 при `Drifted`/`Unknown`. Переприменение только возвращённого — `drift --reapply` штатным `Apply`: история baseline сохраняет исходное состояние, откат после переприменения возвращает состояние до первого apply. Автоматического переприменения и постоянной запланированной задачи нет (ограничение F-05).

**Инварианты (F-07, D-037).** `InvariantsProbe` читает: VBS/HVCI (реестр DeviceGuard), службы HvHost, LxssManager, WinDefend, wuauserv, com.docker.service, компонент VirtualMachinePlatform (DISM), Secure Boot и TPM (PowerShell), пакеты Store и Xbox-стека (PowerShell), число драйверов (pnputil, `oemNN.inf` — без зависимости от языка). `apply` снимает их в baseline до первой записи; сбой зонда останавливает preflight. `verify` сравнивает с последним снимком: присутствовало и изменилось — `Mismatch` (провал); не было до прогона — n/a; не прочитано — `Unknown` (блокирует приёмку, VERIFICATION §9). Фактический запуск Store/WSL/Docker/игр и состав драйверов — ручные пункты приёмки.

## Карточка твика

YAML (ключи camelCase, перечисления строками, регистр не важен) по схеме `record Tweak`; поля — [PARAMETERS](PARAMETERS.md) §2. Файл — одна карточка или список карточек; читаются `*.yml` / `*.yaml` рекурсивно из `catalog/`. Неизвестный ключ — ошибка валидации.

```yaml
id: shell.widgets
title: "…"
verdict: Core            # Core | Standard | Option | Lab
stability: Stable        # Stable | Moderate | Fragile
intent: "что и зачем"
evidence: "измеримая величина эффекта"
actions:
  - id: a1
    registry: { path: 'HKLM\…', name: "…", kind: DWord, data: "0" }
  - id: a2
    service: { name: DiagTrack, start: Disabled }
  - id: a3
    task: { path: '\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip', state: disabled }   # enabled | disabled
# необязательные поля:
category: privacy        # реестр / службы / appx / задачи / приватность / удобство / латентность
scope: machine           # machine | user
risk: T1                 # T0..T4
reversibility: "…"
gate: "…"                # option / FeaturePage
rationale: "…"
breaks: "…"
verification: "…"
delay: none              # none | reboot | relogon
source: "…"
status: proposed         # proposed | accepted | verified | rejected
```

В действии ровно одно из `registry` / `service` / `task` / `appx` / `file` / `feature` / `cleanup` (ACTIONS.md, D-033, D-035). Для `task: disabled` отсутствие задачи в системе считается выполненным (в этой сборке её нет); состояние читается из XML задачи через `schtasks.exe`, не зависит от языка системы. Пути реестра в одинарных кавычках (обратные слэши без экранирования). Данные реестра в каноническом виде: DWord/QWord — десятичное число, Binary — hex, MultiString — строки через `\n`.

Запретный список (Defender / Hyper-V / WSL): отклоняются службы из списка, реестровые пути `...\Services\<запрещённая служба>`, пути с `Windows Defender`, `Windows Advanced Threat Protection`, `Hyper-V`, `\Microsoft\Virtualization`, `\Lxss`, `\WSL`.

## Где лежат данные

`<--data>\<runId>\`: снимок исходного состояния (baseline, не перезаписывается), журнал (строка перед и после каждого действия) и отчёт прогона. Откат идёт по снимку в обратном порядке с проверкой «текущее / снимок / ожидаемое»; расхождение даёт `Conflict`.

## Как добавить твик

1. Создать `catalog/<id>.yml` по схеме выше. Без измеримого `evidence` твик не принимается.
2. Действия — только то, что умеют обработчики (`registry`, `service`, `task`, `appx`, `file`, `feature`, `cleanup`); для каждого заранее ясно значение «после».
3. Проверить: `bareos plan --only <id>`, затем `apply`, `verify`, `revert` на тестовой машине Windows.
4. Отметить в `docs/CHANGELOG.md` и `docs/DECISIONS.md`.


## Валидация каталога

`bareos validate --catalog catalog` загружает все карточки и проверяет их тем же кодом, что `plan/apply` (обязательные поля, `evidence`, уникальность id, запретный список Defender/Hyper-V/WSL, формат действий). Код выхода 2 при ошибке. Запускается в CI. Для редакторов (подсказки и подсветка в VS Code) лежит JSON-схема `catalog/tweak.schema.json`; источником истины остаётся код движка.
