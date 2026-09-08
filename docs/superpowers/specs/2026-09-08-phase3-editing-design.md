# ApriConverter — Фаза 3 (Редактирование): дизайн и спецификация

Дата: 2026-09-08
Статус: черновик, ожидает ревью пользователя

## 1. Цель

Добавить операции редактирования содержимого поверх существующего конвейера конвертации (Фаза 1 MVP + Фаза 2 Performance): обрезка по времени (trim), кадрирование (crop), водяной знак (изображение), субтитры (burn-in), выбор/замена/удаление аудиодорожки, базовые видеофильтры (яркость/контраст/насыщенность, поворот, зеркало).

Редактирование остаётся **опциональным и необязательным** для каждого файла — очередь продолжает работать как раньше (файл → пресет → конвертация) для тех, кому не нужны правки. Настройки редактирования задаются **отдельно для каждого файла** в очереди.

## 2. Архитектура

### 2.1 Выбор подхода: единая обработка за один проход ffmpeg

Рассмотрены три варианта:
- **(A)** Смешать поля редактирования прямо в `EncodingSettings` — отклонено: размывает границу кодирования/редактирования, `FFmpegArgumentBuilder` и так уже нетривиален после Фазы 2.
- **(B)** Отдельная модель `EditSettings` + чистый `FFmpegFilterGraphBuilder`, результат вплетается в тот же единственный вызов ffmpeg, что уже строит `FFmpegArgumentBuilder`. **Выбрано.**
- **(C)** Двухпроходная обработка (сначала правки во временный файл, потом обычное кодирование) — отклонено: удваивает I/O и время, теряет качество на двойном перекодировании.

### 2.2 Новые компоненты (по слоям, как в Фазах 1-2)

**`ApriConverter.Core`** (чистая логика, без FFmpeg/WPF):
- `Models/EditSettings.cs` — новый `record EditSettings` (см. §3).
- `Models/CropRect.cs`, `Models/WatermarkSettings.cs`, `Models/RotationDegrees.cs` — вспомогательные типы.
- `ConversionJob.Edit` — новое опциональное поле (`EditSettings?`), `null` = без правок (полностью обратная совместимость с Фазами 1-2).

**`ApriConverter.FFmpeg`**:
- `FFmpegFilterGraphBuilder.cs` — чистая функция `Build(EditSettings, int sourceWidth, int sourceHeight) -> FilterGraphResult` (видео-цепочка `-vf`, аудио-цепочка `-af`, доп. входные аргументы для замены аудио, `-ss`/`-t` для trim). Тестируется без реального ffmpeg — как `SizeEstimator`/`HardwareAccelSelector` в Фазе 2.
- `FFmpegArgumentBuilder.Build(...)` расширяется: принимает опциональный `EditSettings`, вызывает `FFmpegFilterGraphBuilder` и вплетает результат в общий список аргументов, сохраняя существующую сигнатуру для вызовов без правок (обратная совместимость с Фазой 1/2 юнит-тестами).
- `FFmpegThumbnailService.cs` (новый) — генерирует один preview-кадр (`ffmpeg -ss <T> -i <file> -frames:v 1 <out>.jpg`) для экрана "Редактировать".

**`ApriConverter.App`**:
- `ViewModels/EditViewModel.cs` — состояние экрана редактирования для одного файла: exposes все поля `EditSettings` как `[ObservableProperty]`, команды `ApplyCommand`/`ResetCommand`/`CancelCommand`, свойство `PreviewImagePath`.
- `MainWindow.xaml` — новый раздел "Редактировать" (полноэкранный, не модалка), плюс кнопка/иконка "Edit" в строке очереди на Convert-экране, открывающая его для конкретного `JobItemViewModel`.
- `QueueViewModel` — `AddFileAsync` создаёт job с `Edit = null`; новый метод `OpenEditor(Guid jobId)` / команда, переключающая `NavigationViewModel` на раздел Edit с привязкой к нужному `JobItemViewModel`.

### 2.3 Порядок применения фильтров

Видео-цепочка (`-vf`), в этом порядке:
1. `crop` (если задан) — обрезка кадра до `CropRect`.
2. `transpose`/`hflip`/`vflip` (поворот и зеркало).
3. `eq` (яркость/контраст/насыщенность), если хоть одно значение ≠ 0.
4. `overlay` (водяной знак-изображение), если задан.
5. `subtitles` (burn-in из .srt), если задан.

Аудио — отдельно: если `ReplacementAudioPath` задан, второй `-i` для замены входного аудиопотока (`-map 1:a` вместо `-map 0:a`); если `MuteAudio`, `-an`; иначе `-af` для приглушения не нужен, аудио идёт как в Фазе 1/2. `AudioTrackIndex` управляет `-map 0:a:N` при нескольких аудиодорожках в исходнике.

Trim — не часть `-vf`, а аргументы процесса: `-ss <TrimStart>` перед `-i` (быстрый seek) и `-t <TrimEnd-TrimStart>` после.

## 3. Модель данных

```csharp
namespace ApriConverter.Core.Models;

public sealed record EditSettings
{
    public TimeSpan? TrimStart { get; init; }
    public TimeSpan? TrimEnd { get; init; }
    public CropRect? Crop { get; init; }
    public WatermarkSettings? Watermark { get; init; }
    public string? SubtitleFilePath { get; init; }
    public int? AudioTrackIndex { get; init; }
    public bool MuteAudio { get; init; }
    public string? ReplacementAudioPath { get; init; }
    public double Brightness { get; init; }  // -1.0..1.0, 0 = без изменений
    public double Contrast { get; init; }    // -1.0..1.0, 0 = без изменений
    public double Saturation { get; init; }  // -1.0..1.0, 0 = без изменений
    public RotationDegrees Rotation { get; init; } = RotationDegrees.None;
    public bool FlipHorizontal { get; init; }
    public bool FlipVertical { get; init; }
}

public sealed record CropRect(int X, int Y, int Width, int Height);

public enum WatermarkPosition { TopLeft, TopRight, BottomLeft, BottomRight, Center }

public sealed record WatermarkSettings
{
    public required string ImagePath { get; init; }
    public WatermarkPosition Position { get; init; } = WatermarkPosition.BottomRight;
    public double Scale { get; init; } = 0.15;    // доля от ширины кадра
    public double Opacity { get; init; } = 1.0;   // 0..1
    public int MarginPx { get; init; } = 16;
}

public enum RotationDegrees { None, Rotate90, Rotate180, Rotate270 }
```

`ConversionJob` (существующая модель, Фаза 1) получает новое поле:
```csharp
public EditSettings? Edit { get; set; }
```

## 4. Экран "Редактировать"

**Точка входа:** иконка/кнопка на строке файла в таблице очереди (Convert-экран) — доступна и до, и после конвертации не начата. Открывает полноэкранный раздел (аналог Settings/History по масштабу), не модальное окно — контента много (превью + 6 групп настроек).

**Layout:**
- Слева/сверху — статичный preview-кадр (JPEG, снятый на 10% длительности видео через `FFmpegThumbnailService`), с overlay-элементами поверх (WPF `Canvas`): прямоугольник кропа, блок водяного знака — оба синхронизированы с числовыми полями (двусторонняя привязка: движение overlay двигает числа и наоборот, координаты масштabируются между реальным разрешением видео и отображаемым размером `Image`).
- Справа/снизу — группы настроек, каждая в сворачиваемом `Expander`, по умолчанию свёрнуты/выключены (Edit полностью опционален):
  - **Обрезка** — поля начала/конца времени (текстовый ввод `чч:мм:сс`).
  - **Кадрирование** — X/Y/Width/Height в пикселях.
  - **Водяной знак** — выбор файла (PNG/JPG), позиция (5 пресетов углов/центра), масштаб (слайдер %), прозрачность (слайдер %).
  - **Субтитры** — выбор .srt файла (burn-in).
  - **Аудио** — выпадающий список дорожек (если >1 в исходнике), переключатель "Без звука", кнопка "Заменить на файл…".
  - **Фильтры** — 3 слайдера (яркость/контраст/насыщенность, диапазон -100%..+100%), сегмент-контрол поворота (0°/90°/180°/270°), 2 переключателя зеркала (Г/В).
- Кнопки внизу: "Отмена" (закрыть без сохранения), "Сбросить" (вернуть `EditSettings` к `null`), "Сохранить" (применить `EditSettings` к этому `JobItemViewModel`, вернуться в очередь).

**Валидация/ошибки:**
- Кроп, выходящий за границы исходного кадра — автоматически подрезается (clamp) под реальное разрешение с предупреждающей подписью.
- `TrimStart >= TrimEnd` — кнопка "Сохранить" неактивна, инлайн-сообщение.
- Watermark/subtitle/replacement-audio файл удалён/недоступен на момент запуска конвертации (не на момент настройки) — job переходит в `Failed`, сообщение через существующий `FFmpegErrorTranslator` (расширяется новыми паттернами ffmpeg-ошибок открытия файла-фильтра).

## 5. Тестирование

- **`EditSettingsTests`/`FFmpegFilterGraphBuilderTests`** (TDD, чистая логика) — для каждой операции и их комбинаций проверяется точная построенная `-vf`/`-af`/аргументная строка, включая правильный порядок фильтров (§2.3) и case «`EditSettings = null` → пустая цепочка, `FFmpegArgumentBuilder` ведёт себя как в Фазе 1/2».
- **Интеграционные тесты** (`[SkippableFact]`, реальный ffmpeg, по образцу Фаз 1-2): trim даёт файл ожидаемой длительности; crop даёт файл ожидаемого разрешения; watermark/subtitles burn-in — файл создаётся без ошибок (без пиксельного сравнения — не в рамках этой фазы).
- **`FFmpegThumbnailServiceTests`** — реальный ffmpeg генерирует JPEG-файл ожидаемого размера файла > 0.
- **UI-уровень** (`EditViewModel`) — как и раньше, WPF-биндинги проверяются пользователем вручную при запуске приложения (нет GUI-доступа в среде разработки).

## 6. Вне рамок Фазы 3 (сознательно урезано)

- Текстовый водяной знак (drawtext) — только изображение, как решено при брейнсторминге.
- Внешние субтитры без перекодирования (mux) — только burn-in.
- Живое видеопревью с таймлайном — статичный кадр + числовые поля.
- Множественный/пакетный редактор (применение одних правок ко всей очереди) — каждый файл настраивается отдельно.
- Чёрно-белый режим и размытие — не входят в набор базовых фильтров этой фазы (могут войти в Фазу 4 "продвинутое редактирование").

## 7. Обратная совместимость

`ConversionJob.Edit` — новое nullable-поле, старые сохранённые состояния (если появятся) и весь код Фаз 1-2 продолжают работать без изменений при `Edit = null`. `FFmpegArgumentBuilder.Build` сохраняет обратную совместимость сигнатуры вызова без `EditSettings` (перегрузка или необязательный параметр со значением по умолчанию `null`).

## 8. Уточнения, внесённые при написании implementation-плана

При декомпозиции спеки на задачи (`docs/superpowers/plans/2026-09-08-phase3-editing-implementation.md`) внесены два уточнения:

- **Overlay без перетаскивания.** §4 описывал двустороннюю привязку (перетаскивание рамки кропа/бейджа водяного знака двигает числовые поля и наоборот). План реализует overlay как **только отображение**: рамка/бейдж обновляются вживую при изменении числовых полей, но сами не перетаскиваются мышью. Перетаскивание — реальный, плохо тестируемый юнит-тестами WPF-код с заметно более высоким риском регрессии, чем остальной план (весь остальной план проверяется строковыми assert'ами); вынесено в Фазу 4 ("продвинутое редактирование").
- **`OpenEditor` — на `MainViewModel`, не на `QueueViewModel`.** §2.2 называл точкой входа `QueueViewModel.OpenEditor(Guid jobId)`. План размещает `OpenEditor` на `MainViewModel` (композиционный корень, уже владеющий похожим ручным конструированием `SettingsViewModel`/`BenchmarkViewModel`), поскольку метод должен создавать `EditViewModel` (зависящий от `IThumbnailService`, к которому `QueueViewModel` не имеет иного отношения) и переключать `NavigationViewModel.CurrentSection`. `QueueViewModel` получил только более узкие `GetJob`/`SetJobEdit`.
