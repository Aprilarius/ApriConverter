# ApriConverter — Фаза 2 (Производительность): дизайн и спецификация

Дата: 2026-09-07
Статус: черновик, ожидает ревью пользователя

## 1. Контекст и цель

Фаза 1 (MVP) реализована, отревьюена и передизайнена под систему Modernist — см. [спек Фазы 1](2026-09-06-phase1-mvp-design.md). Этот документ покрывает **Фазу 2** из исходного ТЗ: сжатие до целевого размера, аппаратное ускорение кодирования, бенчмарк железа, управление ресурсами и расширенную библиотеку пресетов. Фазы 3 и 4 (редактирование, продвинутый монтаж) остаются нетронутым бэклогом — будут спроектированы отдельными циклами.

**Цель Фазы 2:** очередь реально работает параллельно и сама себя продолжает; конвертация умеет использовать GPU там, где это возможно, с честным фолбэком на CPU; пользователь может целиться в конкретный размер файла вместо битрейта; настройки производительности в Settings перестают быть декоративными и реально на что-то влияют; библиотека пресетов покрывает основные устройства и соцсети.

## 2. Архитектурные решения и осознанные упрощения

Зафиксированы в диалоге с пользователем перед этим спеком — повторяю здесь, чтобы решение было видно в самом документе, а не только в истории чата:

- **Детекция аппаратных кодеков — через пробное кодирование**, а не по имени GPU из WMI. Точнее (реально проверяет, что конкретный энкодер работает на этой машине с этими драйверами), ценой ~1-2с при старте приложения.
- **"Ограничение GPU в процентах" из исходного ТЗ технически недостижимо** портируемым способом через ffmpeg/NVENC/QSV/AMF — нет кроссвендорного флага "не более X% загрузки". Сведено к практическому эквиваленту: **максимум N GPU-ускоренных заданий одновременно** (по умолчанию 1). Это не то же самое, что троттлинг загрузки, и явно называется так в UI и коде.
- **Бенчмарк показывает числа "до/после" (скорость кодирования на каждом доступном энкодере + рекомендация по параллельности), а не живые графики загрузки CPU/GPU.** Живые GPU-счётчики в Windows нетривиальны (WMI/PerfCounter для `GPU Engine` не всегда доступны без доп. настройки) и дают низкую ценность относительно сложности реализации.
- **Параллельная очередь с автопродолжением — да, реализуется по-настоящему** (не отложено): несколько заданий кодируются одновременно (до значения `SimultaneousConversions`), очередь сама берёт следующий файл по завершении любого — жать "Начать" на каждый файл больше не нужно.
- **Сжатие до размера — поле в существующем диалоге Output Settings**, а не отдельный экран/режим — переиспользует уже спроектированный UI, меньше нового кода.

## 3. Аппаратное ускорение

### 3.1 Детекция (`IHardwareEncoderProbe`)

Новая абстракция в `ApriConverter.Core.Abstractions`:

```csharp
public interface IHardwareEncoderProbe
{
    Task<IReadOnlyList<HardwareEncoderKind>> DetectAvailableEncodersAsync(CancellationToken cancellationToken = default);
}
```

```csharp
public enum HardwareEncoderKind { NvencH264, QsvH264, AmfH264 }
```

Реализация `FFmpegHardwareEncoderProbe` (в `ApriConverter.FFmpeg`) для каждого кандидата (`h264_nvenc`, `h264_qsv`, `h264_amf`) запускает `ffmpeg -f lavfi -i testsrc=duration=1:size=320x240:rate=25 -c:v <encoder> -f null -` и считает энкодер доступным, если процесс завершился с кодом 0. Запускается один раз при старте приложения (асинхронно, не блокирует показ главного окна), результат кэшируется в singleton-сервисе `HardwareCapabilities` на время сессии.

### 3.2 Использование в кодировании

`EncodingSettings` (Core) получает новое поле:
```csharp
public HardwareEncoderKind? HardwareAccel { get; init; } // null = программный кодек
```

`FFmpegArgumentBuilder.MapVideoCodec` расширяется: при заданном `HardwareAccel` и `VideoCodec.H264` возвращает `h264_nvenc`/`h264_qsv`/`h264_amf` вместо `libx264` (для H265 аналогично при наличии `hevc_*` вариантов кандидатов — они добавляются в `HardwareEncoderKind` как `NvencHevc`/`QsvHevc`/`AmfHevc`, детектируются тем же способом).

### 3.3 Фолбэк на CPU

В `QueueViewModel`, при `catch (FFmpegConversionException)`: если у задания `Encoding.HardwareAccel != null`, вместо немедленной пометки `Failed` — один раз повторить с `Encoding = Encoding with { HardwareAccel = null, VideoCodec переводится на libx264/libx265 }`, залогировав факт фолбэка через Serilog. Если и программный кодек падает — тогда `Failed` с переведённым сообщением, как сейчас.

### 3.4 Настройка предпочтения

`AppSettings` получает `PreferredHardwareAccel` (string: `"Auto"`/`"None"`/имя конкретного вендора). В Settings → Performance существующий тумблер "GPU acceleration On/Off" остаётся как быстрый общий рубильник; при "On" фактический энкодер выбирается автоматически из `HardwareCapabilities` (первый доступный в порядке NVENC → QuickSync → AMF, так как NVENC обычно даёт лучшее качество/скорость на потребительских GPU).

## 4. Параллельная очередь с автопродолжением

Это самая рискованная переделка — `QueueViewModel` меняет внутреннюю модель с одного активного задания на несколько.

**Было:** `CancellationTokenSource? _currentJobCts`, `StartNextAsync()` вызывается вручную по кнопке, обрабатывает ровно одно задание.

**Станет:**
```csharp
private readonly Dictionary<Guid, CancellationTokenSource> _runningJobs = new();
private int _maxConcurrency = 1; // из AppSettings.SimultaneousConversions

public void SetMaxConcurrency(int value) => _maxConcurrency = value;

// Вызывается: (а) при явном нажатии "Начать конвертацию" — переименовывается в
// "StartQueueAsync" по смыслу; (б) автоматически из завершения любого задания.
public async Task StartQueueAsync()
{
    while (_runningJobs.Count < _maxConcurrency)
    {
        var job = _queue.GetNextQueued();
        if (job is null) break;
        _ = RunJobAsync(job); // fire-and-forget с ловлей всех исключений внутри — каждое задание независимо
    }
}

private async Task RunJobAsync(ConversionJob job)
{
    var cts = new CancellationTokenSource();
    _runningJobs[job.Id] = cts;
    IsConverting = _runningJobs.Count > 0;
    try
    {
        // ... существующая логика StartNextAsync на одно задание, включая фолбэк из §3.3 ...
    }
    finally
    {
        _runningJobs.Remove(job.Id);
        IsConverting = _runningJobs.Count > 0;
        RecalculateOverallProgress();
        await StartQueueAsync(); // взять следующий, если слот освободился и очередь не пуста
    }
}
```

`OverallProgressPercent` пересчитывается как среднее прогрессов всех `_runningJobs` (не одного, как в Фазе 1). `PauseJob`/`CancelJob`/`ResumeJob` обращаются к `_runningJobs[jobId]` вместо единственного `_currentJobCts`.

**Уточнение к "существующей логике на одно задание" (найдено при самопроверке плана):** Фаза 1 перематериализовывала *весь* `job.Encoding` из живой панели настроек прямо перед стартом задания — это было верно для одного задания за раз, но в параллельной очереди ломает лимит GPU-заданий из §5: если между добавлением файлов пользователь поменял глобальные настройки железа, задание, отобранное планировщиком как "CPU" (по значению на момент добавления), могло бы в момент реального старта тихо перематериализоваться в "GPU" и превысить `MaxSimultaneousGpuJobs`. Поэтому в Фазе 2 перематериализуются только `Container/VideoCodec/AudioCodec/Width/Height/VideoBitrateKbps/AudioBitrateKbps/Fps` (сохраняя починенное в Фазе 1 поведение "изменил битрейт после добавления — он применится"), а `HardwareAccel`/`MaxThreads`/`ProcessPriority` фиксируются один раз при добавлении файла и больше не трогаются.

**Известный риск, на который явно обращаю внимание:** race conditions при параллельном доступе к `_runningJobs` из нескольких асинхронных цепочек (несколько `RunJobAsync` завершаются почти одновременно и одновременно дёргают `StartQueueAsync`) — потребуется либо простая блокировка (`SemaphoreSlim` вокруг секции "проверить свободный слот и взять из очереди"), либо полагаться на то, что WPF-диспетчер сериализует всё на UI-потоке (весь код ViewModel выполняется на UI-потоке через `async`/`await` без `ConfigureAwait(false)`, так что реального параллельного доступа к самим полям `_runningJobs`/`_queue` не будет — гонки исключены тем, что мутации коллекции происходят синхронно между `await`, а не по-настоящему параллельно). Это должно быть явно проверено тестами с несколькими одновременно запущенными фейковыми заданиями.

## 5. Управление ресурсами

- **Лимит CPU-потоков:** `EncodingSettings.MaxThreads` (int?) → `FFmpegArgumentBuilder` добавляет `-threads N`, если задано. Источник значения — `AppSettings.MaxCpuThreads` (0/null = не ограничивать, ffmpeg сам выберет).
- **Приоритет процесса:** `FFmpegProcessRunner` после `process.Start()` выставляет `process.PriorityClass` (enum `System.Diagnostics.ProcessPriorityClass`) из нового `EncodingSettings.ProcessPriority` (по умолчанию `Normal`). Источник — `AppSettings.ProcessPriority` (string: "Idle"/"BelowNormal"/"Normal"/"AboveNormal"/"High").
- **Лимит одновременных задач:** `AppSettings.SimultaneousConversions` (уже существует с Фазы 1, сейчас не используется) → передаётся в `QueueViewModel.SetMaxConcurrency` при старте и при сохранении Settings.
- **"Лимит GPU":** `AppSettings.MaxSimultaneousGpuJobs` (int, по умолчанию 1) — при выборе следующего задания для параллельного запуска (`StartQueueAsync`), если у задания `HardwareAccel != null` и текущее число GPU-заданий в `_runningJobs` уже достигло лимита, это задание пропускается (берётся следующее CPU-задание, если есть), пока не освободится GPU-слот.

**UI для этих трёх новых полей** (закрываю пробел, найденный при самопроверке спека): в Settings → Performance добавляются ещё две строки в том же паттерне "label + `.seg`", что и существующие ("GPU acceleration", "Simultaneous conversions"):
- "Приоритет процесса кодирования" — сегментированный контрол из 3 значений (не 5, чтобы не захламлять UI): Низкий (`BelowNormal`) / Обычный (`Normal`) / Высокий (`AboveNormal`); `Idle`/`High` остаются доступны только через ручную правку `settings.json` для продвинутых пользователей.
- "Лимит CPU-потоков на задание" — сегментированный контрол: Авто (0/не ограничивать) / 2 / 4 / 8.
- Отдельной строки для `MaxSimultaneousGpuJobs` в Settings не добавляю в этой фазе — значение по умолчанию (1) покрывает подавляющее большинство потребительских GPU; ручная правка через `settings.json` доступна, если понадобится увеличить. Названо явно, чтобы не потерялось молча.

## 6. Бенчмарк производительности

`IHardwareBenchmarkService` (Core) + реализация в `ApriConverter.FFmpeg`:
```csharp
public sealed record BenchmarkResult(string EncoderLabel, double RealtimeMultiplier);
public sealed record BenchmarkReport(IReadOnlyList<BenchmarkResult> Results, int RecommendedConcurrency);

public interface IHardwareBenchmarkService
{
    Task<BenchmarkReport> RunAsync(IProgress<string> statusProgress, CancellationToken cancellationToken = default);
}
```

Реализация кодирует один и тот же 3-секундный синтетический клип (`testsrc=duration=3:size=1280x720:rate=30`) сначала через `libx264` (программно), затем через каждый обнаруженный `HardwareEncoderKind`, измеряя `RealtimeMultiplier = длительность_клипа / время_кодирования`. Рекомендация по параллельности — простая, обоснованная эвристика:

```
RecommendedConcurrency =
    аппаратный энкодер доступен и включён  → min(3, HardwareInfo.LogicalProcessorCount / 2)
    иначе (только CPU)                     → max(1, HardwareInfo.LogicalProcessorCount / 4)
```

(У GPU-кодирования CPU почти не занят, поэтому лимит мягче; у чистого CPU-кодирования каждый параллельный x264-процесс серьёзно грузит ядра, поэтому лимит жёстче.) `HardwareInfo` (Core) получает новое поле `LogicalProcessorCount` (заполняется через `Environment.ProcessorCount` — не требует WMI).

UI: в Settings → Performance, под существующими переключателями — кнопка "Проверить производительность", открывающая небольшую панель/диалог с прогрессом ("Тестируем libx264…", "Тестируем NVENC…") и результатом: таблица энкодер → скорость, и рекомендация с кнопкой "Применить". `BenchmarkReport` содержит только рекомендованную concurrency (не рекомендованный вендор — "Авто" уже выбирает лучший доступный по приоритету NVENC→QuickSync→AMF, отдельная рекомендация вендора не нужна), поэтому кнопка "Применить" проставляет только `SimultaneousConversions` в `SettingsViewModel`; пользователь всё ещё должен нажать "Save changes", чтобы значение сохранилось и очередь была переконфигурирована — "Применить" только предзаполняет поле, не сохраняет автоматически.

## 7. Сжатие до целевого размера

`SizeEstimator` (уже существующий класс) получает обратную функцию:
```csharp
public static int CalculateBitrateForTargetSize(TimeSpan duration, long targetSizeBytes, int audioBitrateKbps)
{
    if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
    const double containerOverheadFactor = 0.02;
    var totalKbpsBudget = targetSizeBytes * 8.0 / 1000.0 / duration.TotalSeconds / (1 + containerOverheadFactor);
    var videoBitrateKbps = (int)Math.Round(totalKbpsBudget - audioBitrateKbps);
    return Math.Max(100, videoBitrateKbps); // не даём уйти в абсурдно низкий/отрицательный битрейт
}
```
(Симметрично `EstimateBytes` — та же модель контейнерных издержек 2%, просто решённая относительно битрейта.)

`OutputSettingsViewModel` получает:
- `[ObservableProperty] bool TargetSizeMode`
- `[ObservableProperty] int TargetSizeMb = 25`
- При `TargetSizeMode == true`: `VideoBitrateKbps` больше не выставляется пользователем напрямую — пересчитывается через `CalculateBitrateForTargetSize` при изменении `TargetSizeMb`/`SourceDuration`/`AudioBitrateKbps`, а `EstimatedSizeBytes` в этом режиме просто равен `TargetSizeMb * 1024 * 1024` (с точностью до округления битрейта).

UI: в диалоге Output Settings, под сегментированным контролом формата — ещё один сегментированный переключатель "По битрейту / По размеру"; при "По размеру" слайдер битрейта скрывается, вместо него — поле ввода МБ и текст "Итоговый битрейт видео: ~N кбит/с" (не редактируемый, только для информации).

## 8. Расширенная библиотека пресетов

Дополняю `BuiltInPresets.All` (сейчас 5 записей) новыми, без изменения структуры данных:

| Пресет | Контейнер | Кодек | Разрешение | Битрейт видео | Битрейт аудио |
|---|---|---|---|---|---|
| iPhone (H.265) | MP4 | H265 | исходное | 6000 | 128 |
| Android (широкая совместимость) | MP4 | H264 | исходное | 6000 | 128 |
| PlayStation 5 | MP4 | H264 | 1920×1080 | 10000 | 192 |
| Xbox | MP4 | H264 | 1920×1080 | 10000 | 192 |
| TikTok | MP4 | H264 | 1080×1920 | 5000 | 128 |
| X (Twitter) | MP4 | H264 | 1280×720 | 5000 | 128 |
| LinkedIn | MP4 | H264 | 1920×1080 | 5000 | 128 |

Итого 12 пресетов. В диалоге Output Settings карточки пресетов уже находятся в `UniformGrid Columns="2"` внутри `ItemsControl` — при 12 элементах это просто больше строк, `ScrollViewer`-обёртка вокруг списка карточек уже нужна (сейчас её нет — добавляю, так как без неё диалог не влезет по высоте).

## 9. Обработка ошибок

- Ошибка в `IHardwareEncoderProbe` (ffmpeg не найден, не отвечает) — трактуется как "аппаратное ускорение недоступно", не показывается пользователю как ошибка (это фоновая, необязательная проверка при старте).
- Провал конкретного аппаратного кодирования во время реальной конвертации — фолбэк на CPU по §3.3, с записью в лог обеих попыток.
- Провал бенчмарка на одном из энкодеров (например, драйвер отвалился между стартовой детекцией и запуском бенчмарка) — этот энкодер просто не попадает в итоговую таблицу результатов, бенчмарк не падает целиком.

## 10. Тестирование

- `SizeEstimator.CalculateBitrateForTargetSize` — юнит-тесты (граничные случаи: очень маленький/большой целевой размер, нулевая длительность бросает исключение).
- `FFmpegArgumentBuilder` — тесты на маппинг `HardwareEncoderKind` → строка энкодера, на `-threads N`, на отсутствие `-threads` при `MaxThreads == null`.
- `FFmpegHardwareEncoderProbe` — интеграционный тест против реального `tools/ffmpeg/ffmpeg.exe` (как в Фазе 1: `[SkippableFact]`, пропускается при отсутствии бинарников); тест не предполагает конкретный результат (машина CI может не иметь GPU) — только что метод не бросает исключение и возвращает список (возможно пустой).
- `IHardwareBenchmarkService` — эвристика `RecommendedConcurrency` тестируется как чистая функция (не через реальное кодирование) отдельным статическим методом; полный `RunAsync` — необязательный интеграционный smoke-тест (реально кодирует, проверяет что возвращает хотя бы результат для libx264).
- `QueueViewModel` — новый набор тестов на параллельный сценарий: несколько файлов в очереди, `SimultaneousConversions = 2`, оба должны стартовать; завершение одного автоматически подтягивает третий; лимит GPU-заданий соблюдается; `PauseJob`/`CancelJob` адресуются к правильному заданию среди нескольких активных.

## 11. Как проверить (для пользователя)

```bash
dotnet build
dotnet test
```
Визуально: запустить приложение, добавить несколько файлов, выставить "Одновременные конвертации" = 2 в Settings, нажать "Начать конвертацию" — должны стартовать два файла сразу, и после завершения одного автоматически подхватиться третий. В диалоге Output Settings — переключить "По размеру", ввести МБ, убедиться что оценка размера соответствует. В Settings → Performance — нажать "Проверить производительность", посмотреть результат.
