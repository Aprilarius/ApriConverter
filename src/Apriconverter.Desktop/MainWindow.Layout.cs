using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Apriconverter.Desktop;

public partial class MainWindow
{
    private bool inspectorCloseApproved;
    private void ApproveInspectorClose(object? sender, EventArgs e) { inspectorCloseApproved = true; Close(); }
    private void WorkspaceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.WorkspaceSection) or nameof(MainViewModel.HasFile)) UpdateAdaptiveLayout();
        if (e.PropertyName == nameof(MainViewModel.SelectedFile)) Avalonia.Threading.Dispatcher.UIThread.Post(ScrollToSelected);
        if (e.PropertyName == nameof(MainViewModel.HasPendingInspectorAction) && DataContext is MainViewModel { HasPendingInspectorAction: true })
            Avalonia.Threading.Dispatcher.UIThread.Post(() => this.FindControl<Button>("StayInDraftButton")?.Focus());
    }
    private void ScrollToSelected() { if (DataContext is MainViewModel { SelectedFile: { } item }) this.FindControl<ListBox>("QueueList")!.ScrollIntoView(item); }
    private static bool IsTextInput(object? source) => source is Control control && new[] { control }.Concat(control.GetVisualAncestors().OfType<Control>())
        .Any(c => c is TextBox or Button or ToggleButton or ComboBox or Slider or NumericUpDown);
    private void UpdateAdaptiveLayout()
    {
        if (DataContext is not MainViewModel vm) return;
        var narrow = Bounds.Width < 1060;
        vm.IsNarrowWorkspace = narrow; vm.CompactWindow = Bounds.Height < 650;
        var body = this.FindControl<Grid>("WorkspaceBody")!;
        var queue = this.FindControl<Border>("QueuePane")!;
        var details = this.FindControl<Grid>("DetailsPane")!;
        var preview = this.FindControl<Border>("PreviewDrawer")!;
        var inspector = this.FindControl<Grid>("InspectorPane")!;
        var budget = this.FindControl<Grid>("BudgetAndOptions")!;
        var options = this.FindControl<Border>("OptionsCard")!;
        var queueWidth = Bounds.Width >= 1280 ? Math.Clamp(Bounds.Width * .33, 360, 460) : 320;
        body.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : queueWidth.ToString(CultureInfo.InvariantCulture) + ",*");
        body.ColumnSpacing = narrow ? 0 : 14;
        body.Margin = narrow ? new Thickness(14, 8, 14, 4) : new Thickness(16, 14, 16, 8);
        queue.Classes.Set("narrow", narrow);
        // Keep the first queue row readable when warnings occupy the compact footer.
        var compactQueue = narrow && vm.CompactWindow;
        queue.Padding = new Thickness(compactQueue ? 8 : 14);
        this.FindControl<Grid>("QueueLayout")!.RowSpacing = compactQueue ? 4 : 10;
        this.FindControl<ListBox>("QueueList")!.Classes.Set("compactRows", !narrow && Bounds.Width < 1280);
        Grid.SetColumn(details, narrow ? 0 : 1);
        queue.IsVisible = !narrow || vm.WorkspaceSection == 0;
        details.IsVisible = !narrow || vm.WorkspaceSection != 0;
        preview.IsVisible = !narrow || vm.WorkspaceSection == 2;
        inspector.IsVisible = !narrow || vm.WorkspaceSection == 1;
        details.RowDefinitions = new RowDefinitions(narrow ? "*" : "Auto,12,*");
        Grid.SetRow(inspector, narrow ? 0 : 2);
        var previewLayout = this.FindControl<Grid>("PreviewLayout")!;
        var previewControls = this.FindControl<StackPanel>("PreviewControls")!;
        var viewport = this.FindControl<Grid>("MediaViewport")!;
        var horizontalPreview = !narrow && Bounds.Width >= 1120;
        previewLayout.ColumnDefinitions = new ColumnDefinitions(horizontalPreview ? "Auto,*" : "*");
        previewLayout.RowDefinitions = new RowDefinitions(horizontalPreview ? "Auto" : "Auto,Auto");
        Grid.SetColumn(previewControls, horizontalPreview ? 1 : 0);
        Grid.SetRow(previewControls, horizontalPreview ? 0 : 1);
        if (horizontalPreview) {
            var h = vm.HasFile ? Math.Clamp(Bounds.Height * .21, 156, 200) : 112;
            viewport.Height = h;
            viewport.Width = Math.Round(h * 16d / 9d);
        } else {
            viewport.Width = double.NaN;
            viewport.Height = narrow ? Math.Clamp(Bounds.Height - 380, 100, 240) : (vm.HasFile ? 176 : 110);
        }
        var sideBySide = Bounds.Width >= 1080;
        budget.ColumnDefinitions = new ColumnDefinitions(sideBySide ? "42*,58*" : "*");
        budget.RowDefinitions = new RowDefinitions(sideBySide ? "Auto" : "Auto,Auto");
        Grid.SetColumn(options, sideBySide ? 1 : 0); Grid.SetRow(options, sideBySide ? 0 : 1);
        var footer = this.FindControl<Grid>("FooterLayout")!;
        footer.ColumnDefinitions = new ColumnDefinitions(narrow ? "*,120,Auto" : "*,290,126,Auto");
        footer.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
        var output = this.FindControl<StackPanel>("OutputPanel")!;
        Grid.SetColumnSpan(output, narrow ? 3 : 1);
        var resources = this.FindControl<StackPanel>("ResourcePanel")!;
        Grid.SetColumn(resources, narrow ? 0 : 1); Grid.SetRow(resources, narrow ? 1 : 0);
        var parallel = this.FindControl<StackPanel>("ParallelPanel")!;
        Grid.SetColumn(parallel, narrow ? 1 : 2); Grid.SetRow(parallel, narrow ? 1 : 0);
        var run = this.FindControl<StackPanel>("RunActions")!;
        Grid.SetColumn(run, narrow ? 2 : 3); Grid.SetRow(run, narrow ? 1 : 0);
        if (this.FindControl<ProgressBar>("FooterProgress") is { } footerProgress) {
            Grid.SetRow(footerProgress, narrow ? 1 : 0);
            Grid.SetColumnSpan(footerProgress, narrow ? 3 : 4);
        }
        this.FindControl<Border>("FlowFooter")!.Padding = narrow ? new Thickness(14, 8) : new Thickness(16, 10);
        if (queue.IsVisible) Avalonia.Threading.Dispatcher.UIThread.Post(ScrollToSelected);
        UpdatePreviewHeight();
    }
    private void UpdatePreviewHeight()
    {
        if (DataContext is not MainViewModel vm) return;
        var preview = this.FindControl<Border>("PreviewDrawer")!;
        if (preview.Child is ScrollViewer { Content: StackPanel content }) content.Spacing = vm.IsNarrowWorkspace ? 4 : 8;
        var available = this.FindControl<Grid>("WorkspaceBody")!.Bounds.Height;
        var trim = this.FindControl<Grid>("TrimFields")!.IsVisible ? 44 : 0;
        if (vm.IsNarrowWorkspace && available > 0) this.FindControl<Grid>("MediaViewport")!.Height = Math.Clamp(available - 140 - trim - (vm.Preview.HasError ? 32 : 0), 72, 260);
    }
    private async void PlayInline(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { SelectedFile: { } item } vm) return;
        try {
            vm.OpenPreview(item);
            if (!vm.HasPendingInspectorAction) await vm.Preview.PlayPauseCommand.ExecuteAsync(null);
        } catch (Exception error) { vm.Status = error.Message; }
    }
    private void ToggleTrim(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { SelectedFile: { } item } vm) return;
        vm.ShowFileInspector(item);
        if (vm.HasPendingInspectorAction) return;
        vm.WorkspaceSection = 2;
        var trim = this.FindControl<Grid>("TrimFields")!; trim.IsVisible = !trim.IsVisible;
        UpdatePreviewHeight();
    }
    private void ShowParameters(object? sender, RoutedEventArgs e) { if (DataContext is MainViewModel vm) vm.WorkspaceSection = 1; }
}
