# ApriConverter — Фаза 5 (Раздел «Сжатие»): дизайн и спецификация

Дата: 2026-09-08
Статус: черновик, ожидает ревью пользователя

## 1. Цель

Вынести возможность сжатия видео (управление битрейтом/целевым размером) в отдельный, самостоятельный раздел UI — не как часть диалога «Output settings» или экрана редактирования, а как отдельный пункт навигации со своей очередью, отдельно от обычной конвертации.

Мотивация: сжатие «этого самого файла без изменения формата» — принципиально другой сценарий использования, чем конвертация в другой формат/кодек с полным набором настроек. Разделение делает его самостоятельной, быстро находимой фичей.

## 2. Область действия

### 2.1 Раздел «Сжатие» — что в нём есть

- Новый пункт в сайдбаре, между «Convert» и «History».
- Тот же трёхсостоятельный паттерн экрана, что и у Convert: пустое состояние (дроп-зона) → таблица очереди → тёмный экран прогресса. Полностью переиспользует существующие стили (Modernist design system) и паттерн `ShowEmptyState`/`ShowQueueTable`/`ShowProgress`.
- Настройки сжатия: тот же переключатель «По битрейту» / «По размеру» + слайдеры битрейта (500–25000 кбит/с) и целевого размера (1–2000 МБ), что уже есть в Output settings/Edit-экране — здесь это единственная настройка, доступная пользователю.
- **Нет** выбора контейнера, кодека, разрешения, FPS — они определяются автоматически из исходного файла (см. §3.2).
- **Нет** инструментов редактирования (обрезка/скорость/кадрирование/водяной знак/фильтры/аудио) — это остаётся исключительно в Convert → «Редактировать».

### 2.2 Что не меняется

- Диалог «Output settings» и Compression-секция в экране «Редактировать» (добавленные ранее в этой сессии) остаются как есть — это независимые точки входа к тем же слайдерам для конвертации. Раздел «Сжатие» — третья, самостоятельная точка входа с собственной очередью и без опций формата.
- Очередь Convert, History, Settings не переименовываются и не меняют поведение.

## 3. Архитектура

### 3.1 Проблема: `QueueViewModel` жёстко привязан к `OutputSettingsViewModel`

Сейчас `QueueViewModel` при добавлении файла и при старте джобы строит `EncodingSettings` вызовом `_outputSettings.ToEncodingSettings()` — единого, глобального источника настроек (пользователь явно выбирает контейнер/кодек один раз, и это применяется ко всем файлам). Для раздела «Сжатие» контейнер/кодек должны определяться **индивидуально для каждого файла** (из его собственного исходника), а не из одного общего источника — это несовместимо с текущим жёстким вызовом.

### 3.2 Решение: `IJobDefaultsSource`

Новый интерфейс в `ApriConverter.App.Abstractions` (или `ViewModels`, см. план):

```csharp
public interface IJobDefaultsSource
{
    string OutputFolder { get; }
    void OnFileProbed(MediaFile mediaFile);
    EncodingSettings BuildEncodingSettings(MediaFile mediaFile);
}
```

- `OnFileProbed` вызывается сразу после `IMediaProbe.ProbeAsync` — у `OutputSettingsViewModel` это заменяет текущее прямое присваивание `_outputSettings.SourceDuration = mediaFile.Duration` (используется для live-оценки размера в диалоге).
- `BuildEncodingSettings(mediaFile)` вызывается и при добавлении файла в очередь, и при старте джобы (существующий шаг «пересборка из живых настроек панели» в `QueueViewModel.RunJobAsync`) — получает **тот же самый** `mediaFile`, что уже сохранён в `job.Source`, поэтому пересборка при старте всегда даёт формат, соответствующий ИМЕННО этому файлу, а не последнему добавленному (это заодно устраняет потенциальный источник ошибки, который появился бы при наивной реализации через общее поле).

`QueueViewModel` меняет тип зависимости с конкретного `OutputSettingsViewModel` на `IJobDefaultsSource`. `OutputSettingsViewModel` реализует интерфейс: `BuildEncodingSettings` игнорирует переданный `mediaFile` и возвращает `ToEncodingSettings()` как раньше (полностью обратно совместимое поведение для существующей очереди Convert).

### 3.3 `CompressionSettingsViewModel` — второй источник умолчаний

Новый класс, аналогичный `OutputSettingsViewModel`, но без Container/VideoCodec/AudioCodec/Width/Height/Fps как пользовательских полей:

```csharp
public partial class CompressionSettingsViewModel : ObservableObject, IJobDefaultsSource
{
    [ObservableProperty] private int _videoBitrateKbps = 4000;
    [ObservableProperty] private int _audioBitrateKbps = 128;
    [ObservableProperty] private bool _targetSizeMode;
    [ObservableProperty] private int _targetSizeMb = 25;
    [ObservableProperty] private long _estimatedSizeBytes;
    [ObservableProperty] private string _outputFolder = string.Empty;
    [ObservableProperty] private int? _maxThreads;
    [ObservableProperty] private System.Diagnostics.ProcessPriorityClass _processPriority;

    public void OnFileProbed(MediaFile mediaFile) { /* обновляет длительность для оценки размера */ }

    public EncodingSettings BuildEncodingSettings(MediaFile mediaFile)
    {
        var videoCodec = SourceFormatMapper.MapVideoCodec(mediaFile.VideoCodecName);
        var settings = _settingsStore.Load();
        return new EncodingSettings
        {
            Container = SourceFormatMapper.MapContainer(mediaFile.FilePath),
            VideoCodec = videoCodec,
            AudioCodec = SourceFormatMapper.MapAudioCodec(mediaFile.AudioCodecName),
            VideoBitrateKbps = VideoBitrateKbps,
            AudioBitrateKbps = AudioBitrateKbps,
            // HardwareAccel must be re-selected PER FILE, unlike OutputSettingsViewModel's
            // single precomputed field — Compression's VideoCodec varies per source file
            // (H264/H265/VP9/AV1), and HardwareAccelSelector.Select's result depends on it.
            HardwareAccel = HardwareAccelSelector.Select(videoCodec, settings.GpuAcceleration, settings.PreferredHardwareAccel, _hardwareCapabilities.AvailableEncoders),
            MaxThreads = MaxThreads,
            ProcessPriority = ProcessPriority
            // Width/Height/Fps остаются null — сохраняется исходное разрешение/частота кадров
        };
    }
}
```

Компрессия так же получает аппаратное ускорение, лимит потоков и приоритет процесса, что и обычная конвертация — иначе сжатие было бы неоправданно медленнее без причины. В отличие от `OutputSettingsViewModel.HardwareAccel` (одно закэшированное значение под один глобальный `VideoCodec`), здесь `HardwareAccel` пересчитывается **на каждый файл** внутри `BuildEncodingSettings`, потому что кодек меняется от файла к файлу.

Конструктор принимает те же зависимости, что и `OutputSettingsViewModel` (`HardwareCapabilities`, `ISettingsStore`), плюс метод `RefreshFromSettings()` (пересчитывает `MaxThreads`/`ProcessPriority` из `ISettingsStore` — упрощённый аналог `OutputSettingsViewModel.RefreshHardwareAccel`, без кэширования самого `HardwareAccel`), вызываемый при старте приложения и после сохранения Settings.

Оценка размера (`EstimatedSizeBytes`) пересчитывается по тем же формулам `SizeEstimator`, что уже используются в `OutputSettingsViewModel`/`EditViewModel` — по длительности **последнего добавленного** файла (та же оговорка «оценка для контекста добавления», что и в Output settings; так как у Compression, в отличие от Edit-экрана, нет привязки к одному конкретному уже добавленному job'у).

### 3.4 `SourceFormatMapper` — новый компонент в `ApriConverter.Core`

```csharp
public static class SourceFormatMapper
{
    public static ContainerFormat MapContainer(string filePath); // по расширению файла, фолбэк Mp4
    public static VideoCodec MapVideoCodec(string videoCodecName); // "h264"->H264, "hevc"/"h265"->H265, "vp9"->Vp9, "av1"->Av1, иначе H264
    public static AudioCodec MapAudioCodec(string? audioCodecName); // "aac"->Aac, "mp3"->Mp3, "opus"->Opus, иначе Aac
}
```

Сопоставление регистронезависимое (ffprobe обычно отдаёт нижний регистр, но не полагаемся на это).

### 3.5 Общая История

И Convert, и Compression — это два независимых экземпляра `QueueViewModel` (разные `Items`, разные лимиты параллелизма из тех же настроек `Settings.SimultaneousConversions`/`MaxSimultaneousGpuJobs`), но `HistoryViewModel.TrackQueue` вызывается для ОБОИХ при старте приложения — завершённые джобы из любой очереди попадают в один и тот же список Истории. Различать источник (Convert/Compress) в самой Истории не требуется по этой спеке (не запрошено) — можно добавить позже при необходимости.

### 3.6 Навигация

`AppSection` получает новый член `Compress`; `NavigationViewModel` — `IsCompressActive`; сайдбар — новую кнопку между Convert и History, с иконкой (переиспользуется bolt/сжатие-иконка, например та же, что у «GPU acceleration on», или новая простая иконка «сжатие» — стрелки внутрь). Ярлык — «Сжатие».

## 4. Что происходит с уже существующими Compression-секциями

Ничего — Output settings (глобальный диалог для Convert) и Edit-экран Compression (пер-джобовый override для Convert) остаются без изменений, продолжают работать как раньше. Новый раздел «Сжатие» — независимая третья точка входа с собственной, отдельной от Convert очередью.

## 5. Не-цели (явно вне рамок Фазы 5)

- Никакого выбора контейнера/кодека/разрешения в разделе «Сжатие».
- Никакого редактирования (обрезка/скорость/кадрирование/водяной знак/фильтры) в разделе «Сжатие».
- Разделение Истории по источнику (Convert vs Compress) — не требуется.
- Двухпроходное (2-pass) кодирование для более точного попадания в целевой размер — уже существующий `SizeEstimator`/`CalculateBitrateForTargetSize` остаётся однопроходной оценкой, как и в Output settings/Edit.

## 6. Тестирование

- `SourceFormatMapperTests` (Core) — покрыть все известные коды + фолбэки, регистронезависимость.
- `CompressionSettingsViewModelTests` — зеркалит существующие `OutputSettingsViewModelTests` (оценка размера, режим по размеру/битрейту), плюс проверка, что `BuildEncodingSettings` берёт формат из переданного `MediaFile`, а не хранит собственное состояние формата.
- `QueueViewModelTests` — существующие тесты должны продолжать проходить без изменений после перехода на `IJobDefaultsSource` (используют `OutputSettingsViewModel` как раньше, теперь неявно через интерфейс). Добавить новые тесты: очередь, сконструированная с `CompressionSettingsViewModel`, у двух файлов с разными исходными кодеками/контейнерами каждый получает СВОЙ формат на выходе (а не формат последнего добавленного).
- `NavigationViewModelTests` — новый `IsCompressActive`.
- Ручная проверка (пользователем): реальный проход через новый раздел «Сжатие» в приложении.
