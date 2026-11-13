using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using Apriconverter.Core;
using Avalonia;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
namespace Apriconverter.Desktop;

public sealed record HistoryEntry(string Source, string Status, string? Output, string? Error)
{
    public string Name => Path.GetFileName(Source);
    public bool HasError => !string.IsNullOrWhiteSpace(Error);
    public bool CanReveal => Output is { } path && Path.IsPathFullyQualified(path) && MediaEngine.IsSafeMediaPath(path) && Directory.Exists(Path.GetDirectoryName(path));
}

public partial class MainViewModel
{
    public string[] ThemeChoices { get; } = ["Тёмная", "Светлая", "Системная"];
    public string DownloadFolder => processing.DownloadDirectory;
    public bool CanAdjustVideo => IsVideoOutput && IsTranscoding;
    public bool CanDownload => IsIdle && DownloaderAvailable;
    [ObservableProperty] private string themeChoice = "Тёмная";
    [ObservableProperty] private bool advancedExpanded;
    [ObservableProperty] private string historyMessage = "";
    public ObservableCollection<HistoryEntry> History { get; } = [];
    public bool HasHistory => History.Count > 0;
    public string HistoryCount => History.Count == 0 ? "История пока пуста" : $"Последних записей: {History.Count}";
    public bool UsesExtendedPipeline => EncodeRules.UsesExtendedPipeline(SelectedFormat, Resolution, FrameRate, Preset, Autopilot);
    public bool IsCpuTwoPass => IsVideoOutput && IsTranscoding && SelectedMode == 1 && !UsesExtendedPipeline;
    public bool IsCpuQuality => IsVideoOutput && IsTranscoding && SelectedMode == 0 && UsesExtendedPipeline;
    public bool IsEncoderFixed => IsCpuTwoPass || IsCpuQuality;
    public string FixedEncoderLabel => IsCpuTwoPass ? "CPU · два прохода" : "CPU · режим качества";
    public string EncoderNote => IsCpuTwoPass ? "Точный размер H.264: два прохода на CPU. Выбранный GPU в этом режиме не используется." : IsCpuQuality ? "Этот режим качества обрабатывается на процессоре." : "При недоступном GPU обработка продолжится на CPU.";
    private void RefreshEncoderAvailability()
    {
        foreach (var name in new[] { nameof(CanAdjustVideo), nameof(UsesExtendedPipeline), nameof(IsCpuTwoPass), nameof(IsCpuQuality), nameof(IsEncoderFixed), nameof(FixedEncoderLabel), nameof(EncoderNote) }) OnPropertyChanged(name);
    }
    partial void OnThemeChoiceChanged(string value)
    {
        if (Application.Current is { } app) app.RequestedThemeVariant = value switch { "Светлая" => ThemeVariant.Light, "Системная" => ThemeVariant.Default, _ => ThemeVariant.Dark };
        if (appearanceInitialized) { appearanceDirty = true; FlushAppearance(); }
    }
    [RelayCommand] private void RefreshHistory()
    {
        History.Clear(); HistoryMessage = "";
        try {
            var path = Path.Combine(dataFolder, "history.json");
            if (File.Exists(path)) {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var json = JsonDocument.Parse(stream);
                foreach (var row in json.RootElement.EnumerateArray().Reverse().Take(100)) {
                    var source = row.GetProperty("source").GetString(); if (string.IsNullOrWhiteSpace(source)) continue;
                    History.Add(new(source, row.GetProperty("status").GetString() ?? "—", row.TryGetProperty("output", out var output) ? output.GetString() : null, row.TryGetProperty("error", out var error) ? error.GetString() : null));
                }
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException) { HistoryMessage = "Не удалось прочитать историю: " + e.Message; }
        OnPropertyChanged(nameof(HasHistory)); OnPropertyChanged(nameof(HistoryCount));
    }
    [RelayCommand] private void RevealHistory(HistoryEntry? item)
    {
        if (item == null || !item.CanReveal) { HistoryMessage = "Папка результата больше недоступна."; return; }
        try { Process.Start(new ProcessStartInfo(Path.GetDirectoryName(item.Output!)!) { UseShellExecute = true }); }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { HistoryMessage = e.Message; }
    }
}
