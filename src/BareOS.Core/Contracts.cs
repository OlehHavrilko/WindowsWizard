namespace BareOS.Core;

// ===== Контракты движка. Реализации и тесты пишутся против них. =====

/// <summary>Тип значения реестра.</summary>
public enum RegKind { DWord, QWord, String, ExpandString, MultiString, Binary }

/// <summary>Значение реестра как данные: существует ли, тип, данные в строковом каноническом виде
/// (DWord/QWord — десятичное число, Binary — hex, MultiString — через '\n').</summary>
public sealed record RegValue(bool Exists, RegKind Kind = RegKind.String, string? Data = null)
{
    public static readonly RegValue Missing = new(false);
}

/// <summary>Доступ к реестру. Windows-реализация — RegistryAccess, в тестах — FakeRegistry.</summary>
public interface IRegistryAccess
{
    RegValue Read(string path, string name);                 // path: "HKLM\SOFTWARE\..."
    void Write(string path, string name, RegValue value);    // Exists=false => удалить значение
    bool KeyExists(string path);
    /// <summary>Удаляет ключ, только если в нём нет ни значений, ни подключей (откат ключей, созданных apply).</summary>
    void DeleteKeyIfEmpty(string path);
}

/// <summary>Доступ к службам Windows.</summary>
/// <summary>Тип запуска. AutomaticDelayed = Start=2 и DelayedAutostart=1 (иначе откат терял бы «отложенный запуск»).
/// Новые значения добавляются только в конец: baseline хранит enum строкой, порядок не важен, но имена — да.</summary>
public enum StartType { Boot, System, Automatic, Manual, Disabled, Unknown, AutomaticDelayed }
/// <param name="Running">Служба запущена в момент чтения; не участвует в сравнении «применено/не применено», нужна для остановки при apply и запуска при revert.</param>
public sealed record ServiceState(bool Exists, StartType Start = StartType.Unknown, bool Running = false);
public interface IServiceAccess
{
    ServiceState Read(string name);
    void SetStartType(string name, StartType start);
    void StopService(string name);
    void StartService(string name);
}

/// <summary>Состояние задачи планировщика. Enabled значим только при Exists.</summary>
public sealed record TaskState(bool Exists, bool Enabled = false);
public interface ITaskAccess
{
    TaskState Read(string path);                  // path: "\Microsoft\Windows\...\Имя"
    void SetEnabled(string path, bool enabled);
}

/// <summary>Доступ к приложениям Appx (UWP/MSIX). Шаблон имени — как в Get-AppxPackage -Name: только буквы, цифры, '.', '_', '-' и '*'.</summary>
public interface IAppxAccess
{
    /// <summary>Полные имена найденных пакетов: установленные для любого пользователя ("installed:...")
    /// и предустановленные для новых пользователей ("provisioned:..."). Пусто — приложения нет.</summary>
    IReadOnlyList<string> Find(string namePattern);
    /// <summary>Удаляет пакеты (для всех пользователей) и записи provisioned. Необратимо: пакет возвращается только из Store/winget.</summary>
    void Remove(string namePattern);
}

/// <summary>Состояние необязательного компонента Windows (DISM optional feature). Enabled значим только при Exists.
/// «Ожидает перезагрузки» (Enable/Disable Pending) считается целевым состоянием: Disable Pending = Enabled=false.</summary>
public sealed record FeatureState(bool Exists, bool Enabled = false);

/// <summary>Доступ к необязательным компонентам Windows (D-035). Имя — только [A-Za-z0-9._-], как у Appx без '*'.</summary>
public interface IFeatureAccess
{
    /// <summary>Exists=false — такого компонента в этой сборке нет.</summary>
    FeatureState Read(string name);
    /// <summary>Включает (/Enable-Feature /All /NoRestart) или отключает (/Disable-Feature /NoRestart). Код 3010 (нужна перезагрузка) — не ошибка.</summary>
    void SetEnabled(string name, bool enabled);
}

/// <summary>Одноразовая очистка (D-035) и замер свободного места на системном диске.</summary>
public interface ICleanupAccess
{
    /// <summary>Свободное место на системном диске, байт.</summary>
    long FreeBytes();
    /// <summary>dism /Online /Cleanup-Image /StartComponentCleanup (без /ResetBase).</summary>
    void ComponentStore();
    /// <summary>Содержимое %WINDIR%\Temp и %TEMP% текущего пользователя; занятые файлы пропускаются молча.</summary>
    void Temp();
}

/// <summary>Состояние одного инварианта (SAFETY §1, F-07): Id и каноническая строка значения.
/// Absent — компонента не было до прогона (проверка неприменима, n/a); префикс "unknown:" — прочитать не удалось.</summary>
public sealed record InvariantState(string Id, string Value)
{
    public const string Absent = "<absent>";
    public const string UnknownPrefix = "unknown:";
    public bool IsUnknown => Value.StartsWith(UnknownPrefix, StringComparison.Ordinal);
}

/// <summary>Чтение инвариантов: Secure Boot, TPM, VBS/HVCI, гипервизор, WSL, Store, Xbox-стек,
/// Windows Update, Defender, Docker, драйверы. Только чтение; Windows-реализация — InvariantsProbe, в тестах — фейк.</summary>
public interface IInvariantsProbe
{
    IReadOnlyList<InvariantState> Read();
}

/// <summary>Состояние файла: существует ли, SHA-256 содержимого (в верхнем регистре), путь резервной копии (только в baseline).</summary>
public sealed record FileState(bool Exists, string? Sha256 = null, string? BackupPath = null);

/// <summary>Доступ к файлам для действия file (копирование ресурса с откатом). Пути dest могут содержать %ENV%.</summary>
public interface IFileAccess
{
    FileState Read(string dest);
    /// <summary>SHA-256 ресурса (путь относительно каталога ресурсов); бросает, если ресурса нет.</summary>
    string SourceHash(string source);
    /// <summary>Копирует существующий dest в резервную копию и возвращает её путь.</summary>
    string Backup(string dest, string tag);
    void Copy(string source, string dest);
    void Restore(string backupPath, string dest);
    void Delete(string dest);
}

/// <summary>Запись значения реестра через локальную групповую политику (Registry.pol + gpupdate), когда UCPD
/// блокирует прямую запись (D-031). Сама защита ОС не снимается — это обходной, а не отключающий путь.</summary>
public interface IPolicyWriter
{
    /// <summary>value.Exists=false — снять значение через политику (маркер удаления). Возвращает true, если после
    /// gpupdate текущее значение реестра стало ожидаемым; false не бросает (вызывающий сообщает BlockedByOS).</summary>
    bool TrySet(string path, string name, RegValue value);
}

/// <summary>Среда выполнения: всё, что трогает систему. Tasks и Policy необязательны
/// (null => действия task недоступны / обход UCPD через групповую политику недоступен).
/// Invariants необязателен: null => apply не снимает инварианты, verify их не проверяет.</summary>
public sealed record EngineEnv(IRegistryAccess Registry, IServiceAccess Services, Func<DateTimeOffset> Now, ITaskAccess? Tasks = null, IPolicyWriter? Policy = null, IAppxAccess? Appx = null, IFileAccess? Files = null, IFeatureAccess? Features = null, ICleanupAccess? Cleanup = null, IInvariantsProbe? Invariants = null);

// ===== Декларативное описание твика =====

public enum Stability { Stable, Moderate, Fragile }      // класс устойчивости к обновлениям (D-024)
public enum Verdict { Core, Standard, Option, Lab }

/// <summary>Одно действие твика. Ровно одно из: Registry, Service, Task, Appx, File, Feature или Cleanup.</summary>
public sealed record TweakAction(
    string Id,
    RegistryTarget? Registry = null,
    ServiceTarget? Service = null,
    TaskTarget? Task = null,
    AppxTarget? Appx = null,
    FileTarget? File = null,
    FeatureTarget? Feature = null,
    CleanupTarget? Cleanup = null);

public sealed record RegistryTarget(string Path, string Name, RegKind Kind, string Data);
public sealed record ServiceTarget(string Name, StartType Start);
/// <summary>Задача планировщика: ожидаемое состояние Enabled. Для Enabled=false отсутствие задачи считается выполненным.</summary>
public sealed record TaskTarget(string Path, bool Enabled);
/// <summary>Приложение Appx, которое должно отсутствовать (удалено для всех пользователей и из provisioned). Восстановить из baseline нельзя (D-033).</summary>
public sealed record AppxTarget(string Name);
/// <summary>Файл-ресурс, который должен лежать в dest: Source — путь относительно каталога ресурсов, Dest — путь с %ENV%. Откат возвращает прежний файл или удаляет созданный.</summary>
public sealed record FileTarget(string Source, string Dest);

/// <summary>Необязательный компонент Windows: ожидаемое состояние Enabled. Для Enabled=false отсутствие компонента в сборке считается выполненным (D-035).</summary>
public sealed record FeatureTarget(string Name, bool Enabled);
/// <summary>Вид одноразовой очистки (D-035).</summary>
public enum CleanupKind { ComponentStore, Temp }
/// <summary>Одноразовая необратимая очистка: apply запускает её всегда, verify всегда Verified, revert ничего не делает.</summary>
public sealed record CleanupTarget(CleanupKind Kind);

/// <summary>Карточка твика (читается из YAML каталога catalog/, ключи camelCase; PARAMETERS §2).
/// Поля после Actions необязательны.</summary>
public sealed record Tweak(
    string Id,                       // "privacy.telemetry"
    string Title,
    Verdict Verdict,
    Stability Stability,
    string Intent,                   // что и зачем
    string Evidence,                 // чем измеряется эффект (требование: без измеримого эффекта твик не входит)
    IReadOnlyList<TweakAction> Actions,
    string? Category = null,         // registry / service / appx / task / privacy / convenience / latency
    string? Scope = null,            // machine / user
    string? Risk = null,             // T0..T4 (SAFETY)
    string? Reversibility = null,    // что нужно для возврата; "irreversible" фиксируется явно
    string? Gate = null,             // option / FeaturePage
    string? Rationale = null,        // зачем
    string? Breaks = null,           // что ломает
    string? Verification = null,     // как верификатор подтверждает результат
    string? Delay = null,            // none / reboot / relogon
    string? Source = null,           // источник и применимость
    string? Status = null);          // proposed / accepted / verified / rejected

// ===== План, снимок, отчёт =====

public enum ActionStatus { Planned, Started, Applied, AlreadyApplied, Failed, Skipped, Unknown, Verified, Mismatch, Reverted, Conflict, NothingToRevert,
    /// <summary>Запись/удаление запретила сама ОС (драйвер UCPD защищает ключ, D-030). Не ошибка движка: apply/revert/verify не дают из-за него код 1.
    /// Добавлено в конец: имена в журналах и отчётах строковые.</summary>
    BlockedByOS }

public sealed record PlanEntry(string TweakId, string ActionId, string Target, string Before, string Expected);
public sealed record Plan(string FormatVersion, string RunId, DateTimeOffset CreatedAt, IReadOnlyList<PlanEntry> Entries);

/// <summary>Снимок исходного состояния одной цели. Одно из Registry/Service/Task/File/Feature заполнено (для Appx — AppxPackages; для Cleanup состояния нет).</summary>
/// <param name="KeyExisted">Для реестра: существовал ли ключ до apply (если нет — revert удаляет его, когда он пуст).</param>
public sealed record BaselineEntry(string TweakId, string ActionId, RegValue? Registry, ServiceState? Service, TaskState? Task = null, bool? KeyExisted = null, string? AppxPackages = null, FileState? File = null, FeatureState? Feature = null);
/// <param name="IsRevertMarker">Снимок, записанный после успешного отката: состояние целей после revert. Граница истории —
/// PickBaseline не заглядывает за него, поэтому уже откатанный apply не «воскресает» при следующем откате.</param>
/// <param name="Invariants">Снимок инвариантов до первой записи (F-07). null — движок работал без IInvariantsProbe
/// или baseline старой версии формата; verify в этом случае даёт Unknown (приёмку блокирует).</param>
public sealed record Baseline(string FormatVersion, string BaselineId, DateTimeOffset CreatedAt, IReadOnlyList<BaselineEntry> Entries, bool IsRevertMarker = false, IReadOnlyList<InvariantState>? Invariants = null);

/// <summary>Запись журнала/отчёта: статус + доказательство (значение до/после/ожидаемое).</summary>
public sealed record ReportEntry(string TweakId, string ActionId, ActionStatus Status, string Before, string After, string Expected, string? Error = null);
public sealed record Report(string FormatVersion, string RunId, string Command, DateTimeOffset At, IReadOnlyList<ReportEntry> Entries)
{
    public bool Ok => Entries.All(e => e.Status is ActionStatus.Applied or ActionStatus.AlreadyApplied or ActionStatus.Verified
                                            or ActionStatus.Reverted or ActionStatus.NothingToRevert or ActionStatus.Skipped
                                            or ActionStatus.BlockedByOS);
}

/// <summary>Хранилище прогонов: %ProgramData%\BareOS\runs\&lt;runId&gt;\ (путь передаётся снаружи).
/// Baseline пишется атомарно (temp + replace) и НЕ перезаписывается.</summary>
public interface IRunStore
{
    void SaveBaseline(Baseline baseline);            // бросает, если такой baseline уже есть
    Baseline? LoadLatestBaseline();
    /// <summary>Все baseline, от старых к новым. Revert ищет по каждой цели снимок, сделанный перед реальным изменением,
    /// поэтому повторный apply (когда всё уже применено) не «затирает» исходное состояние.</summary>
    IReadOnlyList<Baseline> LoadBaselines();   // по возрастанию CreatedAt
    void SaveReport(Report report);
    void SaveJournalLine(string runId, ReportEntry entry);   // append перед/после каждого действия
    Report? LoadReport(string runId);
    Report? LoadLatestReport();
    /// <summary>Все отчёты по возрастанию At: манифест для Drift Guard (F-05).</summary>
    IReadOnlyList<Report> LoadReports();
}

// ===== Движок =====

public interface ITweakEngine
{
    Plan Plan(IReadOnlyList<Tweak> tweaks);                          // только чтение
    Report Apply(IReadOnlyList<Tweak> tweaks);                       // baseline -> preflight -> применение -> verify каждого шага
    Report Verify(IReadOnlyList<Tweak> tweaks, bool checkInvariants = false);   // текущее == ожидаемое; checkInvariants — плюс инварианты SAFETY §1 (F-07)
    Report VerifyInvariants();                                       // только инварианты, без карточек
    Report Revert(IReadOnlyList<Tweak> tweaks);                      // по baseline (последний снимок цели до её изменения), в обратном порядке; 3-way: текущее/baseline/ожидаемое, иначе Conflict
    /// <summary>Drift Guard (F-05): сверка текущего состояния с манифестом последнего apply. Только чтение;
    /// переприменение возвращённого — отдельный Apply по DriftedTweakIds, с явного подтверждения.</summary>
    DriftReport Drift(IReadOnlyList<Tweak> catalog);
}

// ===== Drift Guard (F-05) =====

public enum DriftStatus { Ok, Drifted, Unknown, NotApplicable }
public sealed record DriftEntry(string TweakId, string ActionId, string Target, string Expected, string Current, DriftStatus Status, string? Note = null);
/// <summary>Результат сверки с манифестом последнего apply: Drifted — система вернула значение (обновление, стороннее ПО),
/// Ok — на месте, NotApplicable — сверка неприменима (очистка, откат, нет apply), Unknown — сверить нельзя (карточка удалена).</summary>
public sealed record DriftReport(string FormatVersion, string RunId, string SourceRunId, DateTimeOffset At, IReadOnlyList<DriftEntry> Entries)
{
    public bool Ok => Entries.All(e => e.Status is DriftStatus.Ok or DriftStatus.NotApplicable);
    public IReadOnlyList<string> DriftedTweakIds => Entries.Where(e => e.Status == DriftStatus.Drifted).Select(e => e.TweakId).Distinct().ToList();
}
