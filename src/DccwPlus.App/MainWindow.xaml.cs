using System.Diagnostics;
using System.Globalization;
using DccwPlus.Core.Presets;
using DccwPlus.Core.Storage;
using DccwPlus.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace DccwPlus.App;

public sealed partial class MainWindow : Window
{
    public MainViewModel Model { get; } = new();
    private bool _updating = true;
    private bool _updatingBindings;
    private bool _updatingLanguage;
    private CancellationTokenSource? _photoLoad;
    private SoftwareBitmap? _referenceBitmap;
    private bool _closed;
    private string _page = "home";
    private static readonly Dictionary<string, (string Title, string Subtitle)> Pages = new()
    {
        ["calibration"] = ("CalibrationTitle", "CalibrationCardDescription"),
        ["analysis"] = ("Analysis", "AnalysisSubtitle"),
        ["presets"] = ("Presets", "PresetsSubtitle"),
        ["references"] = ("References", "ReferenceMessage"),
        ["settings"] = ("Settings", "SettingsCardDescription"),
    };
    private readonly StartupService _startup = new();
    private readonly CalibrationBindingService _bindings = new(DataPaths.DefaultRoot);
    private CalibrationRestoreReport? _lastRestore;
    private sealed record BindingOption(CalibrationBinding Binding, string Label);
    private sealed record LanguageOption(string Code, string Label);
    public MainWindow()
    {
        InitializeComponent(); Root.DataContext = Model; Title = "DCCW++";
        // No backdrop: Mica would tint the window with the desktop wallpaper, and this interface stays neutral on purpose.
        ExtendsContentIntoTitleBar = true; SetTitleBar(TitleBar);
        DisplayWindowPlacement.SizeInitialWindow(this, new(1180, 940));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "App.ico"));
        Workspace.Initialize(Model, this);
        Workspace.PreviewUiUpdated += UpdateBackgroundPreview;
        Workspace.ReferencePhotoPlacementFailed += () => ReferencePlacementWarning.IsOpen = true;
        Closed += (_, _) =>
        {
            _closed = true;
            CancelPhotoLoad();
            ClearReferencePhoto();
        };
        ShowPage("home");
        UpdateLanguage(); _updating = false;
        Root.Loaded += async (_, _) => await RefreshStartupAsync();
        Activated += async (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated && SettingsPanel.Visibility == Visibility.Visible)
                await RefreshStartupAsync();
        };
    }

    internal WizardLaunchOutcome PrepareWizardLaunch(WizardLaunchRequest request)
    {
        var outcome = Workspace.PrepareWizardLaunch(request);
        if (outcome == WizardLaunchOutcome.Opened) ShowPage("calibration");
        return outcome;
    }

    // One page at a time. The launch page lists the capabilities; every other page is a drill-down with a back button.
    private void ShowPage(string page, string? displayId = null)
    {
        if (page != "home" && !Pages.ContainsKey(page)) page = "home";
        bool changed = page != _page;
        if (page != "references") Workspace.CloseReferencePhoto();
        _page = page;
        bool home = page == "home";
        Visibility crumb = home ? Visibility.Collapsed : Visibility.Visible;
        Home.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        PageHost.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
        BackButton.Visibility = crumb;
        CrumbSeparator.Visibility = crumb;
        CrumbTitle.Visibility = crumb;
        Workspace.Visibility = page == "calibration" ? Visibility.Visible : Visibility.Collapsed;
        PageScroll.Visibility = page == "calibration" ? Visibility.Collapsed : Visibility.Visible;
        PresetsPanel.Visibility = page == "presets" ? Visibility.Visible : Visibility.Collapsed;
        ReferencesPanel.Visibility = page == "references" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;
        Analysis.Visibility = page == "analysis" ? Visibility.Visible : Visibility.Collapsed;
        Workspace.SetCalibrationPageVisible(page == "calibration");
        if (page == "analysis") Analysis.Refresh(displayId);
        if (home) Home.Refresh();
        UpdatePageHeader();
        UpdateBackgroundPreview();
        Model.Status = "";
        if (page == "settings")
        {
            RefreshBindings();
            _ = RefreshStartupAsync();
        }
        if (page == "presets") UpdatePresetSelection();
        if (changed)
        {
            // Drilling in enters from the right; going back enters from the left. Both ride the expo-out curve.
            if (home) Motion.Enter(Home, 0, -18f, 0f, Motion.Short);
            else
            {
                Motion.Enter(PageHeader, 0, 22f, 0f, Motion.Medium);
                Motion.Enter(PageBody, 40, 28f, 0f, Motion.Medium);
            }
        }
        if (changed) FocusPage();
    }

    // The clicked card or back button collapses with the focus still on it, and focus would land on the title-bar home button
    // with its tooltip over the page header. Parking focus on the page's scroll region keeps the next Tab on the new page;
    // the scroll regions hide their focus rectangle, which would otherwise frame the whole page.
    private void FocusPage()
    {
        if (_page == "calibration") Workspace.FocusContent();
        else if (_page == "home") Home.FocusContent();
        else PageScroll.Focus(FocusState.Programmatic);
    }

    // An explicit width keeps the header and the scrolling body on the same column at every window size.
    private void PageHostSizeChanged(object sender, SizeChangedEventArgs e) => PageColumn.Width = Math.Min(e.NewSize.Width, 1120);

    private void UpdatePageHeader()
    {
        if (_page == "home") return;
        var (title, subtitle) = Pages[_page];
        PageTitle.Text = Model.Text[title];
        PageSubtitle.Text = Model.Text[subtitle];
        CrumbTitle.Text = Model.Text[title];
    }

    private void HomeNavigated(string page, string? displayId) => ShowPage(page, displayId);

    private void BackClicked(object sender, RoutedEventArgs e) => ShowPage("home");

    private void HomeClicked(object sender, RoutedEventArgs e) => ShowPage("home");

    private void BackKeyInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_page == "home") return;
        args.Handled = true;
        ShowPage("home");
    }
    private void UpdateBackgroundPreview()
    {
        CancelPreviewKey.IsEnabled = Workspace.CanCancelPreview;
        bool pending = Workspace.HasPendingPreviewRecovery;
        bool show = Workspace.Visibility != Visibility.Visible && (Workspace.HasActivePreview || pending);
        if (show)
        {
            BackgroundPreview.Message = Model.Text[pending ? "RecoveryMessage" : "PreviewOutsideWizard"];
            BackgroundPreview.Severity = pending ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
            BackgroundPreviewAction.Content = Model.Text[pending ? "Calibration" : "CancelCalibration"];
            BackgroundPreviewAction.IsEnabled = pending || Workspace.CanCancelPreview;
        }
        BackgroundPreview.IsOpen = show;
        UpdateReferencePhotoAction();
    }
    private async void CancelPreviewKeyInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!Workspace.CanCancelPreview) return;
        args.Handled = true;
        await Workspace.CancelPreviewAsync();
    }
    private async void BackgroundPreviewActionClicked(object sender, RoutedEventArgs e)
    {
        if (Workspace.HasPendingPreviewRecovery) ShowPage("calibration");
        else await Workspace.CancelPreviewAsync();
    }
    private void RefreshClicked(object sender, RoutedEventArgs e)
    { try { RefreshPresetSelection((PresetList.SelectedItem as CalibrationPreset)?.Id); } catch (Exception ex) { ShowError(ex); } }
    private async void ImportClicked(object sender, RoutedEventArgs e) => await ImportPresetAsync(asCopy: false);
    private async void ImportCopyClicked(object sender, RoutedEventArgs e) => await ImportPresetAsync(asCopy: true);
    private async Task ImportPresetAsync(bool asCopy)
    {
        try
        {
            var picker = new FileOpenPicker(); picker.FileTypeFilter.Add(".json"); InitializePicker(picker);
            var file = await picker.PickSingleFileAsync(); if (file is null) return;
            var imported = Model.PresetStore.Import(file.Path, asCopy);
            RefreshPresetSelection(imported.Preset.Id);
            Model.Status = imported.AlreadyPresent
                ? string.Format(Model.Text["PresetAlreadyImported"], imported.Preset.Name)
                : Model.Text["Imported"] + " " + imported.Preset.Name;
        }
        catch (Exception ex) { ShowError(ex); }
    }
    private async void ExportClicked(object sender, RoutedEventArgs e)
    {
        if (PresetList.SelectedItem is not CalibrationPreset preset) { Model.Status = Model.Text["SelectPreset"]; return; }
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = "preset.dccw" };
            picker.FileTypeChoices.Add("DCCW++", new List<string> { ".json" }); InitializePicker(picker);
            var file = await picker.PickSaveFileAsync(); if (file is null) return;
            Model.PresetStore.Export(preset.Id, file.Path, overwrite: true); Model.Status = Model.Text["Exported"] + " " + file.Path;
        }
        catch (Exception ex) { ShowError(ex); }
    }
    private void LoadClicked(object sender, RoutedEventArgs e)
    {
        if (PresetList.SelectedItem is not CalibrationPreset preset) { Model.Status = Model.Text["SelectPreset"]; return; }
        Workspace.LoadPreset(preset); ShowPage("calibration");
    }
    private void RefreshPresetSelection(Guid? id)
    {
        Model.RefreshPresets();
        PresetList.SelectedItem = Model.Presets.FirstOrDefault(p => p.Id == id);
    }
    private void PresetSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePresetSelection();
    private void UpdatePresetSelection()
    {
        if (PresetList is null || RenamePresetButton is null || DeletePresetButton is null || PresetBindingsText is null) return;
        bool empty = Model.Presets.Count == 0;
        PresetList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        PresetsEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        RenamePresetButton.IsEnabled = false;
        DeletePresetButton.IsEnabled = false;
        PresetBindingsText.Text = "";
        if (PresetList.SelectedItem is not CalibrationPreset preset) return;
        try
        {
            RenamePresetButton.IsEnabled = true;
            var bindings = Model.PresetStore.BindingsFor(preset.Id);
            DeletePresetButton.IsEnabled = bindings.Count == 0;
            if (bindings.Count > 0)
                PresetBindingsText.Text = string.Format(Model.Text["PresetBoundTo"],
                    string.Join(", ", bindings.Select(b => b.DisplayName).Distinct()));
        }
        catch (Exception ex) { ShowError(ex); }
    }
    private async void RenamePresetClicked(object sender, RoutedEventArgs e)
    {
        if (PresetList.SelectedItem is not CalibrationPreset preset) return;
        try
        {
            var name = new TextBox { Header = Model.Text["PresetName"], Text = preset.Name, MaxLength = 100 };
            var dialog = new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                Title = Model.Text["RenamePreset"],
                Content = name,
                PrimaryButtonText = Model.Text["RenamePreset"],
                CloseButtonText = Model.Text["Dismiss"],
                DefaultButton = ContentDialogButton.Primary,
            };
            name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var updated = Model.PresetStore.Rename(preset.Id, name.Text);
            RefreshPresetSelection(updated.Id);
            Model.Status = string.Format(Model.Text["PresetRenamed"], updated.Name);
        }
        catch (Exception ex) { ShowError(ex); }
    }
    private async void DeletePresetClicked(object sender, RoutedEventArgs e)
    {
        if (PresetList.SelectedItem is not CalibrationPreset preset) return;
        try
        {
            if (!await ConfirmAsync("DeletePreset", "DeletePresetConfirm", preset.Name)) return;
            _bindings.DeletePreset(preset.Id);
            RefreshPresetSelection(null);
            Model.Status = string.Format(Model.Text["PresetDeleted"], preset.Name);
        }
        catch (PresetOperationException ex) when (ex.Code == "preset_in_use")
        {
            UpdatePresetSelection();
            Model.Status = Model.Text["PresetInUse"];
        }
        catch (Exception ex) { ShowError(ex); }
    }
    private async Task<bool> ConfirmAsync(string title, string question, string name)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = Model.Text[title],
            Content = new TextBlock { Text = string.Format(Model.Text[question], name), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = Model.Text[title],
            CloseButtonText = Model.Text["Dismiss"],
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
    private async void ChoosePhotosClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker(); foreach (string type in new[] { ".png", ".jpg", ".jpeg", ".tif", ".tiff" }) picker.FileTypeFilter.Add(type);
            InitializePicker(picker); var files = await picker.PickMultipleFilesAsync();
            if (_closed || files.Count == 0) return;
            PhotoPicker.ItemsSource = files; PhotoPicker.SelectedIndex = 0;
            ReferenceEmpty.Visibility = Visibility.Collapsed; PhotoPicker.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { ShowError(ex); }
    }
    private async void PhotoChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_closed) return;
        CancelPhotoLoad();
        ClearReferencePhoto();
        ReferencePhotoError.IsOpen = false;
        ReferencePlacementWarning.IsOpen = false;
        UpdateReferencePhotoAction();
        if (PhotoPicker.SelectedItem is not StorageFile file) return;
        using var request = new CancellationTokenSource();
        _photoLoad = request;
        SoftwareBitmap? bitmap = null;
        try
        {
            var displays = Model.Displays.ToArray();
            using var stream = await file.OpenReadAsync().AsTask(request.Token);
            bitmap = await ReferencePhotoDecoder.DecodeAsync(stream, displays, request.Token);
            if (_photoLoad != request) return;
            var image = new SoftwareBitmapSource();
            await image.SetBitmapAsync(bitmap).AsTask(request.Token);
            if (_photoLoad != request) return;
            ReferencePhoto.Source = image;
            _referenceBitmap = bitmap;
            bitmap = null;
            UpdateReferencePhotoAction();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (_photoLoad == request)
            {
                ClearReferencePhoto();
                ReferencePhotoError.IsOpen = true;
                UpdateReferencePhotoAction();
            }
        }
        finally
        {
            if (_photoLoad == request) _photoLoad = null;
            bitmap?.Dispose();
        }
    }
    private void CancelPhotoLoad()
    {
        var pending = _photoLoad;
        _photoLoad = null;
        pending?.Cancel();
    }
    private void ClearReferencePhoto()
    {
        Workspace.CloseReferencePhoto();
        ReferencePhoto.Source = null;
        _referenceBitmap?.Dispose();
        _referenceBitmap = null;
    }
    private void ReferenceFullScreenClicked(object sender, RoutedEventArgs e)
    {
        if (ReferencePhoto.Source is not { } image || PhotoPicker.SelectedItem is not StorageFile file) return;
        ReferencePlacementWarning.IsOpen = false;
        Workspace.OpenReferencePhoto(image, file.Name, ReferenceFullScreenButton);
    }
    private void UpdateReferencePhotoAction()
    {
        bool hasPhoto = ReferencePhoto.Source is not null;
        // The frame only exists while a photo is loaded; an empty frame would read as a stray bar under the empty state.
        ReferencePhotoFrame.Visibility = hasPhoto ? Visibility.Visible : Visibility.Collapsed;
        ReferenceFullScreenButton.IsEnabled = hasPhoto && Workspace.CanOpenReferencePhoto;
    }
    private async void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingLanguage || LanguagePicker.SelectedItem is not LanguageOption item || item.Code == Model.Text.Language) return;
        try
        {
            Model.Text.Language = item.Code;
            Model.SettingsStore.Save(new() { Language = Model.Text.Language });
            UpdateLanguage();
            RefreshBindings();
            UpdatePresetSelection();
            await RefreshStartupAsync();
        }
        catch (Exception ex) { ShowError(ex); }
    }
    private void UpdateLanguage()
    {
        Root.Language = Model.Text.EffectiveLanguage; Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = Model.Text.EffectiveLanguage;
        UpdatePageHeader();
        Home.UpdateLanguage();
        Analysis.UpdateLanguage();
        LanguageOption[] languages =
        [
            new("system", Model.Text["SystemLanguage"]), new("en-US", "English"),
            new("zh-Hans", "简体中文"), new("zh-Hant", "繁體中文")
        ];
        _updatingLanguage = true;
        try
        {
            LanguagePicker.ItemsSource = languages;
            LanguagePicker.SelectedItem = languages.First(item => item.Code == Model.Text.Language);
        }
        finally { _updatingLanguage = false; }
    }
    private async Task RefreshStartupAsync(bool? enabled = null)
    {
        if (_updating) return;
        _updating = true;
        StartupToggle.IsEnabled = false;
        try
        {
            if (enabled is bool request)
            {
                try { await _startup.SetEnabledAsync(request); }
                catch (Exception ex) { ShowError(ex); }
            }
            var state = await _startup.GetAsync();
            StartupToggle.IsOn = state.IsEnabled;
            StartupToggle.IsEnabled = (state.CanEnable || state.IsEnabled) && !state.State.Contains("Policy", StringComparison.Ordinal);
            StartupStateText.Text = Model.Text["StartupState_" + state.State];
            StartupSettingsLink.Visibility = state.State == "DisabledByUser" ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { ShowError(ex); StartupSettingsLink.Visibility = Visibility.Collapsed; }
        finally { _updating = false; }
    }
    private async void StartupChanged(object sender, RoutedEventArgs e) => await RefreshStartupAsync(StartupToggle.IsOn);

    private void OpenWindowsStartupSettingsClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void RefreshRestoreResultsClicked(object sender, RoutedEventArgs e) => RefreshBindings();

    private void RefreshBindings()
    {
        _updatingBindings = true;
        try
        {
            string? selectedKey = (BindingPicker.SelectedItem as BindingOption)?.Binding.PersistenceKey;
            _lastRestore = _bindings.LastStartupReport();
            var library = _bindings.Inspect();
            UpdateRestoreReport(library.InvalidFiles.Count);
            var bindings = library.Bindings;
            var displays = bindings.Count == 0 ? [] : new WindowsDisplayService().Enumerate();
            var options = bindings.Select(binding =>
            {
                var matches = displays.Where(d => d.PersistenceKey == binding.PersistenceKey).ToArray();
                string location = matches.Length switch
                {
                    0 => Model.Text["BindingDisconnected"],
                    1 => matches[0].DeviceName,
                    _ => Model.Text["BindingAmbiguous"]
                };
                return new BindingOption(binding, $"{binding.DisplayName} ({location})");
            }).ToArray();
            BindingPicker.ItemsSource = options;
            BindingPicker.IsEnabled = options.Length > 0;
            BindingPicker.SelectedItem = options.FirstOrDefault(o => o.Binding.PersistenceKey == selectedKey) ?? options.FirstOrDefault();
            UpdateBindingState();
        }
        catch (Exception ex) { BindingToggle.IsEnabled = false; RemoveBindingButton.IsEnabled = false; ShowError(ex); }
        finally { _updatingBindings = false; }
    }

    private void UpdateRestoreReport(int invalidBindingFiles)
    {
        var culture = CultureInfo.GetCultureInfo(Model.Text.EffectiveLanguage);
        string summary = Model.Text["RestoreReportNone"];
        if (_lastRestore is { } report)
        {
            string trigger = Model.Text[report.Trigger switch
            {
                "sign_in" => "RestoreTriggerSignIn",
                "resume" => "RestoreTriggerResume",
                "display_changed" => "RestoreTriggerDisplayChanged",
                _ => "RestoreTriggerUnknown"
            }];
            string time = report.Time.ToLocalTime().ToString("g", culture);
            summary = string.Format(culture, Model.Text["RestoreReportSummary"], time, trigger);
            if (report.Reason != "restore_finished") summary += " " + DescribeRestoreReason(report.Reason);
        }
        if (invalidBindingFiles > 0)
            summary += " " + string.Format(culture, Model.Text["RestoreBindingFilesInvalid"], invalidBindingFiles);
        RestoreReportText.Text = summary;
    }

    private string DescribeRestoreReason(string reason)
    {
        string? key = reason switch
        {
            "no_bindings_enabled" => "RestoreNoBindings",
            "startup_disabled" => "RestoreStartupDisabled",
            "startup_unavailable" => "StartupState_unavailable",
            "preview_busy" => "RestorePreviewBusy",
            "recovery_required" => "RecoveryMessage",
            "binding_disabled" => "RestoreBindingDisabled",
            "display_disconnected" => "RestoreDisplayDisconnected",
            "display_identity_ambiguous" => "RestoreDisplayAmbiguous",
            "display_state_changed" or "recovery_target_changed" => "RestoreDisplayChanged",
            "sdr_path_blocked" => "SdrRequired",
            "shared_source_blocked" => "MirroredDisplay",
            "mhc2_profile_blocked" => "Mhc2ProfileBlocked",
            "remote_session_blocked" => "RemoteCalibrationBlocked",
            "profile_selection_changed" or "external_profile_change" => "RestoreProfileChanged",
            "profile_file_changed" => "IccFileChanged",
            "profile_file_unavailable" => "IccFileUnavailable",
            "profile_state_unavailable" or "profile_scope_unavailable" => "ProfileStateUnavailable",
            "profile_device_unavailable" => "ProfileDeviceUnavailable",
            "curve_read_failed" => "CurveReadUnavailable",
            "external_curve_change" => "RestoreCurveChanged",
            "restore_data_unavailable" => "RestoreDataUnavailable",
            _ => null
        };
        return key is null ? string.Format(Model.Text["RestoreReasonCode"], reason) : Model.Text[key];
    }

    private void BindingSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingBindings || BindingToggle is null) return;
        _updatingBindings = true;
        try { UpdateBindingState(); }
        finally { _updatingBindings = false; }
    }
    private void UpdateBindingState()
    {
        var option = BindingPicker.SelectedItem as BindingOption;
        BindingToggle.IsEnabled = option is not null;
        RemoveBindingButton.IsEnabled = option is not null;
        BindingToggle.IsOn = option?.Binding.RestoreEnabled == true;
        if (option is null)
        {
            BindingStateText.Text = Model.Text["BindingNone"];
            return;
        }
        var last = _lastRestore?.Bindings.FirstOrDefault(b => b.PersistenceKey == option.Binding.PersistenceKey);
        string key = last?.Status switch
        {
            "restored" => "BindingLastRestored",
            "unchanged" => "BindingLastUnchanged",
            "recovery-pending" => "BindingLastPending",
            "failed" or "reverted" => "BindingLastFailed",
            "skipped" or "superseded" => "BindingLastSkipped",
            _ => "BindingNoResult"
        };
        string message = Model.Text[key];
        if (last is not null && last.Status is not ("restored" or "unchanged"))
            message += " " + DescribeRestoreReason(last.ReasonCode);
        BindingStateText.Text = message;
    }
    private void BindingChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingBindings || BindingPicker.SelectedItem is not BindingOption option) return;
        try { _bindings.SetEnabled(option.Binding.PersistenceKey, BindingToggle.IsOn); }
        catch (Exception ex) { ShowError(ex); }
        RefreshBindings();
    }
    private async void RemoveBindingClicked(object sender, RoutedEventArgs e)
    {
        if (BindingPicker.SelectedItem is not BindingOption option) return;
        try
        {
            if (!await ConfirmAsync("RemoveDisplayBinding", "RemoveBindingConfirm", option.Binding.DisplayName)) return;
            _bindings.Remove(option.Binding.PersistenceKey);
            RefreshBindings();
            UpdatePresetSelection();
        }
        catch (Exception ex) { ShowError(ex); }
    }
    private void InitializePicker(object picker) => WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
    private void ShowError(Exception ex) => Model.Status = Model.Text["Error"] + " " + ex.Message;
}
