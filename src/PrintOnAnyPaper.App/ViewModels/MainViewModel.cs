using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using PrintOnAnyPaper.App.Views;
using PrintOnAnyPaper.Core.Models;
using PrintOnAnyPaper.Core.Services;

namespace PrintOnAnyPaper.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly AppSettings _settings;
    private readonly PrintEngine _printEngine = new();
    private readonly Dictionary<string, byte[]> _driverDevModes = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _editDebounceTimer;
    private bool _suppressUpdates;
    private bool _isPrinting;

    // Printers
    private string? _selectedPrinter;
    private PrinterCapabilityInfo? _activeCapabilities;
    private string? _selectedPaperSource;
    private string? _selectedResolution;
    private int _globalCopies = 1;
    private ColorRenderMode _globalColorMode = ColorRenderMode.Auto;
    private bool _enableA4CompatibilityFallback;
    private TrayFeedAlignment _compatibilityTrayAlignment = TrayFeedAlignment.TopCenter;

    // Paper & Presets
    private PaperSizeSpec? _selectedPreset;
    private double _paperWidthDisplay = 105.0;
    private double _paperHeightDisplay = 148.5;
    private bool _isTemporarySize;
    private PresetSuggestion? _nearestSuggestion;
    private PresetSuggestion? _nearestPrinterForm;
    private string _formStatusMessage = string.Empty;

    // Unified Page Margin (shared across Individual & A4 Collage modes, stored internally in exact mm)
    private double _marginTopMm = 4.0;
    private double _marginRightMm = 4.0;
    private double _marginBottomMm = 4.0;
    private double _marginLeftMm = 4.0;
    private bool _marginUniform = true;
    private bool _hasInitializedPageMargin;

    // Detected printer hardware unprintable margin (printable area reference for warnings & dead-zone preview)
    private MarginSpec _detectedPrinterMargin = MarginSpec.DefaultPrinter();
    private bool _detectedPrinterMarginWasFallback = true;

    // Layout (per item, stored internally in exact mm)
    private PaperOrientationMode _orientationMode = PaperOrientationMode.Auto;
    private ImageScalingMode _scalingMode = ImageScalingMode.FitToPrintable;
    private double _scalePercent = 100.0;
    private double _customWidthMm;
    private double _customHeightMm;
    private bool _lockAspectRatio = true;
    private ContentAlignment9 _alignment = ContentAlignment9.Center;
    private double _offsetXMm;
    private double _offsetYMm;
    private int _itemCopies = 1;

    // Image Adjustments (per item)
    private double _brightness;
    private double _contrast;
    private ColorRenderMode _itemColorMode = ColorRenderMode.Auto;
    private bool _isCropMode;

    // Workflow & Preview
    private PrintWorkflowMode _workflowMode = PrintWorkflowMode.Individual;
    private PrintScopeMode _printScope = PrintScopeMode.CurrentItem;
    private int _selectedInspectorTab;
    private QueueItemViewModel? _selectedItem;
    private LayoutResult? _activeLayout;
    private ImageSource? _activeImage;
    private double _zoomFactor = 1.0;
    private int _renderVersion;
    private string _statusMessage = "Ready. Add images or paste from clipboard (Ctrl+V).";
    private string _diagnosticsLogText = "No print job executed yet. Expand to inspect driver capabilities and DEVMODE traces.";

    // Collage
    private PaperSizeSpec? _selectedCollageSheetPreset;
    private CollageLayoutResult _collageResult = new();
    private int _collagePageIndex;
    private bool _isCollageMoveUnlocked;
    private string? _selectedCollageTileKey;
    private bool _isEditingItemFromCollage;
    private double _collageItemScalePercent = CollageItemLayout.DefaultScalePercent;
    private double _collageItemWidthMm;
    private double _collageItemHeightMm;
    private CollageResizeSession? _activeResizeSession;

    public MainViewModel(AppSettings settings)
    {
        _settings = settings;
        _editDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(95) };
        _editDebounceTimer.Tick += (_, _) =>
        {
            _editDebounceTimer.Stop();
            RefreshActivePreviewBitmap();
        };

        AddImagesCommand = new RelayCommand(AddImages);
        PasteClipboardCommand = new RelayCommand(PasteFromClipboard);
        RemoveItemCommand = new RelayCommand(p => RemoveItem(p as QueueItemViewModel));
        MoveItemUpCommand = new RelayCommand(p => MoveItem(p as QueueItemViewModel, -1));
        MoveItemDownCommand = new RelayCommand(p => MoveItem(p as QueueItemViewModel, +1));
        ClearQueueCommand = new RelayCommand(ClearQueue, () => QueueItems.Count > 0);
        SelectAllCommand = new RelayCommand(() => SetAllSelected(true), () => QueueItems.Count > 0);
        SelectNoneCommand = new RelayCommand(() => SetAllSelected(false), () => QueueItems.Count > 0);
        ApplyLayoutToAllCommand = new RelayCommand(ApplyLayoutToAll, () => SelectedItem is not null && QueueItems.Count > 1);

        RefreshPrintersCommand = new RelayCommand(RefreshPrinters);
        AutoReadPrinterMarginCommand = new RelayCommand(AutoReadPrinterMargin, () => !string.IsNullOrWhiteSpace(SelectedPrinter));
        OpenDriverPropertiesCommand = new RelayCommand(OpenDriverProperties, () => !string.IsNullOrWhiteSpace(SelectedPrinter));
        RegisterWindowsFormCommand = new RelayCommand(RegisterWindowsForm, () => !string.IsNullOrWhiteSpace(SelectedPrinter));

        ApplyFavoritePresetCommand = new RelayCommand(p => { if (p is PaperSizeSpec s) ApplyPreset(s); });
        ToggleFavoritePresetCommand = new RelayCommand(ToggleFavoritePreset);
        SaveCustomPresetCommand = new RelayCommand(SaveCustomPreset);
        DeleteCustomPresetCommand = new RelayCommand(DeleteCustomPreset, () => SelectedPreset is not null && !SelectedPreset.IsBuiltIn);
        ApplySuggestionCommand = new RelayCommand(p => { if (p is PresetSuggestion sug) ApplyPreset(sug.Preset); });

        SetAlignmentCommand = new RelayCommand(p =>
        {
            if (p is string s && Enum.TryParse<ContentAlignment9>(s, true, out var al))
            {
                Alignment = al;
            }
        });
        RotateLeftCommand = new RelayCommand(() => RotateSelected(-90), () => SelectedItem is not null);
        RotateRightCommand = new RelayCommand(() => RotateSelected(90), () => SelectedItem is not null);
        FlipHorizontalCommand = new RelayCommand(FlipHorizontalSelected, () => SelectedItem is not null);
        FlipVerticalCommand = new RelayCommand(FlipVerticalSelected, () => SelectedItem is not null);
        ResetPositionCommand = new RelayCommand(ResetPosition, () => SelectedItem is not null);
        ResetCropCommand = new RelayCommand(ResetCrop, () => SelectedItem is not null);
        ResetAdjustmentsCommand = new RelayCommand(ResetAdjustments, () => SelectedItem is not null);
        ToggleCropModeCommand = new RelayCommand(ToggleCropMode, () => SelectedItem is not null && WorkflowMode == PrintWorkflowMode.Individual);

        ZoomInCommand = new RelayCommand(() => ZoomFactor = Math.Min(4.0, Math.Round(ZoomFactor + 0.15, 2)));
        ZoomOutCommand = new RelayCommand(() => ZoomFactor = Math.Max(0.3, Math.Round(ZoomFactor - 0.15, 2)));
        ZoomFitCommand = new RelayCommand(() => ZoomFactor = 1.0);
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        CopyDiagnosticsCommand = new RelayCommand(() => Clipboard.SetText(DiagnosticsLogText));

        PrevCollagePageCommand = new RelayCommand(() => CollagePageIndex = Math.Max(0, CollagePageIndex - 1), () => CollagePageIndex > 0);
        NextCollagePageCommand = new RelayCommand(() => CollagePageIndex = Math.Min(Math.Max(0, CollagePageCount - 1), CollagePageIndex + 1), () => CollagePageIndex < CollagePageCount - 1);
        ResetCollagePositionsCommand = new RelayCommand(ResetCollagePositions, () => HasManualCollageOffsets);
        ResetSelectedCollageTileOffsetCommand = new RelayCommand(ResetSelectedCollageTileOffset, () => IsCollageTileOffsetModified);
        ResetCollageItemScaleCommand = new RelayCommand(() => CollageItemScalePercent = CollageItemLayout.DefaultScalePercent, () => SelectedItem is not null);
        SetCollageItemScalePresetCommand = new RelayCommand(p =>
        {
            if (p is string s && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pct))
            {
                CollageItemScalePercent = pct;
            }
        }, _ => SelectedItem is not null);
        ApplyCollageScaleToAllCommand = new RelayCommand(ApplyCollageScaleToAll, () => SelectedItem is not null && QueueItems.Count > 1);
        FitAllCollageToOnePageCommand = new RelayCommand(FitAllCollageToOnePage, () => QueueItems.Count > 0);
        IncludeSelectedInCollageCommand = new RelayCommand(IncludeSelectedInCollage, () => IsSelectedItemExcludedFromCollage);
        EditSelectedInSingleModeCommand = new RelayCommand(() => EnterSingleImageEdit(SelectedItem), () => SelectedItem is not null);
        BackToCollageCommand = new RelayCommand(ReturnToCollage, () => IsEditingItemFromCollage);
        SwapCollageSheetOrientationCommand = new RelayCommand(SwapCollageSheetOrientation);

        SelectInspectorTabCommand = new RelayCommand(p =>
        {
            if (p is string s && int.TryParse(s, out int tab)) SelectedInspectorTab = tab;
            else if (p is int i) SelectedInspectorTab = i;
        });
        SwapPaperDimensionsCommand = new RelayCommand(SwapPaperDimensions);
        IncrementGlobalCopiesCommand = new RelayCommand(() => GlobalCopies = Math.Min(999, GlobalCopies + 1));
        DecrementGlobalCopiesCommand = new RelayCommand(() => GlobalCopies = Math.Max(1, GlobalCopies - 1));
        IncrementItemCopiesCommand = new RelayCommand(() => ItemCopies = Math.Min(999, ItemCopies + 1), () => SelectedItem is not null);
        DecrementItemCopiesCommand = new RelayCommand(() => ItemCopies = Math.Max(1, ItemCopies - 1), () => SelectedItem is not null);
        DuplicateItemCopiesCommand = new RelayCommand(p =>
        {
            if (p is QueueItemViewModel q)
            {
                q.Copies = Math.Min(999, q.Copies + 1);
                if (q == SelectedItem)
                {
                    _itemCopies = q.Copies;
                    OnPropertyChanged(nameof(ItemCopies));
                }
                if (WorkflowMode == PrintWorkflowMode.A4Collage) RecalculatePreview();
                StatusMessage = $"Set copies for '{q.DisplayName}' to {q.Copies}.";
            }
        });
        SetQuickMarginCommand = new RelayCommand(ApplyQuickMargin);
        FitToPrintableCommand = new RelayCommand(FitToPrintable, () => SelectedItem is not null);
        ResetScaleCommand = new RelayCommand(() => ScalePercent = 100.0, () => SelectedItem is not null);
        ResetBrightnessCommand = new RelayCommand(() => Brightness = 0.0, () => SelectedItem is not null);
        ResetContrastCommand = new RelayCommand(() => Contrast = 0.0, () => SelectedItem is not null);

        QueueItems.CollectionChanged += (_, _) => NotifyQueueStateChanged();

        PrintCommand = new RelayCommand(ExecutePrint, CanExecutePrint);

        ReloadPresets();
        RefreshPrinters();
        if (!_hasInitializedPageMargin && _settings.PageMargin is not null)
        {
            ApplyPageMarginToUi(_settings.PageMargin);
            _hasInitializedPageMargin = true;
        }
        SyncPaperInputsFromSpec(_settings.DefaultPaperSize);
        UpdateSuggestions();
        RecalculatePreview();
    }

    public ObservableCollection<QueueItemViewModel> QueueItems { get; } = new();
    public ObservableCollection<string> InstalledPrinters { get; } = new();
    public ObservableCollection<PrinterSourceInfo> PaperSources { get; } = new();
    public ObservableCollection<PrinterResolutionInfo> PrinterResolutions { get; } = new();
    public ObservableCollection<PaperSizeSpec> AllPresets { get; } = new();
    public ObservableCollection<PaperSizeSpec> FavoritePresets { get; } = new();
    public ObservableCollection<PaperSizeSpec> CollageSheetPresets { get; } = new();

    public Array MeasurementUnits => Enum.GetValues(typeof(MeasurementUnit));
    public Array OrientationModes => Enum.GetValues(typeof(PaperOrientationMode));
    public Array ScalingModes => Enum.GetValues(typeof(ImageScalingMode));
    public Array ColorModes => Enum.GetValues(typeof(ColorRenderMode));
    public Array PrintScopes => Enum.GetValues(typeof(PrintScopeMode));
    public Array TrayAlignments => Enum.GetValues(typeof(TrayFeedAlignment));

    public ICommand AddImagesCommand { get; }
    public ICommand PasteClipboardCommand { get; }
    public ICommand RemoveItemCommand { get; }
    public ICommand MoveItemUpCommand { get; }
    public ICommand MoveItemDownCommand { get; }
    public ICommand ClearQueueCommand { get; }
    public ICommand SelectAllCommand { get; }
    public ICommand SelectNoneCommand { get; }
    public ICommand ApplyLayoutToAllCommand { get; }
    public ICommand RefreshPrintersCommand { get; }
    public ICommand AutoReadPrinterMarginCommand { get; }
    public ICommand OpenDriverPropertiesCommand { get; }
    public ICommand RegisterWindowsFormCommand { get; }
    public ICommand ApplyFavoritePresetCommand { get; }
    public ICommand ToggleFavoritePresetCommand { get; }
    public ICommand SaveCustomPresetCommand { get; }
    public ICommand DeleteCustomPresetCommand { get; }
    public ICommand ApplySuggestionCommand { get; }
    public ICommand SetAlignmentCommand { get; }
    public ICommand RotateLeftCommand { get; }
    public ICommand RotateRightCommand { get; }
    public ICommand FlipHorizontalCommand { get; }
    public ICommand FlipVerticalCommand { get; }
    public ICommand ResetPositionCommand { get; }
    public ICommand ResetCropCommand { get; }
    public ICommand ResetAdjustmentsCommand { get; }
    public ICommand ToggleCropModeCommand { get; }
    public ICommand ZoomInCommand { get; }
    public ICommand ZoomOutCommand { get; }
    public ICommand ZoomFitCommand { get; }
    public ICommand ToggleThemeCommand { get; }
    public ICommand CopyDiagnosticsCommand { get; }
    public ICommand PrevCollagePageCommand { get; }
    public ICommand NextCollagePageCommand { get; }
    public ICommand ResetCollagePositionsCommand { get; }
    public ICommand ResetSelectedCollageTileOffsetCommand { get; }
    public ICommand ResetCollageItemScaleCommand { get; }
    public ICommand SetCollageItemScalePresetCommand { get; }
    public ICommand ApplyCollageScaleToAllCommand { get; }
    public ICommand FitAllCollageToOnePageCommand { get; }
    public ICommand IncludeSelectedInCollageCommand { get; }
    public ICommand EditSelectedInSingleModeCommand { get; }
    public ICommand BackToCollageCommand { get; }
    public ICommand SwapCollageSheetOrientationCommand { get; }
    public ICommand SelectInspectorTabCommand { get; }
    public ICommand SwapPaperDimensionsCommand { get; }
    public ICommand IncrementGlobalCopiesCommand { get; }
    public ICommand DecrementGlobalCopiesCommand { get; }
    public ICommand IncrementItemCopiesCommand { get; }
    public ICommand DecrementItemCopiesCommand { get; }
    public ICommand DuplicateItemCopiesCommand { get; }
    public ICommand SetQuickMarginCommand { get; }
    public ICommand FitToPrintableCommand { get; }
    public ICommand ResetScaleCommand { get; }
    public ICommand ResetBrightnessCommand { get; }
    public ICommand ResetContrastCommand { get; }
    public ICommand PrintCommand { get; }

    public Func<PrintPageItem, ImageSource?> CollageImageLookup => item =>
    {
        var vm = QueueItems.FirstOrDefault(q => q.Id == item.Id);
        return vm?.GetPreviewImage(GlobalColorMode == ColorRenderMode.Auto ? null : GlobalColorMode);
    };

    public Func<string, (double X, double Y)> CollageOffsetLookup => tileKey =>
    {
        var placement = FindCollagePlacement(tileKey);
        if (placement is not null)
        {
            return (
                Math.Round(placement.DestRectMm.X - placement.AutoDestRectMm.X, 2),
                Math.Round(placement.DestRectMm.Y - placement.AutoDestRectMm.Y, 2));
        }

        return _settings.CollageSettings.ManualOffsets.TryGetValue(tileKey, out var off)
            ? (off.OffsetXMm, off.OffsetYMm)
            : (0.0, 0.0);
    };

    #region Properties

    public bool IsDarkTheme
    {
        get => _settings.IsDarkTheme;
        set
        {
            if (_settings.IsDarkTheme != value)
            {
                _settings.IsDarkTheme = value;
                App.ApplyTheme(value);
                SaveSettings();
                OnPropertyChanged();
                OnPropertyChanged(nameof(ThemeButtonLabel));
                RenderVersion++;
            }
        }
    }

    public string ThemeButtonLabel => IsDarkTheme ? "Light" : "Dark";

    public MeasurementUnit Unit
    {
        get => _settings.Unit;
        set
        {
            if (_settings.Unit != value)
            {
                // Always convert from the exact underlying mm spec (never round-trip display values).
                var exactPaper = SelectedItem?.Model.PaperSize ?? _settings.DefaultPaperSize;
                _settings.Unit = value;
                _suppressUpdates = true;
                _paperWidthDisplay = UnitConverter.RoundForUnit(exactPaper.WidthMm, value);
                _paperHeightDisplay = UnitConverter.RoundForUnit(exactPaper.HeightMm, value);
                _suppressUpdates = false;
                SaveSettings();
                OnPropertyChanged();
                OnPropertyChanged(nameof(UnitSuffix));
                OnPropertyChanged(nameof(PaperWidthDisplay));
                OnPropertyChanged(nameof(PaperHeightDisplay));
                NotifyUnitDependentProperties();
                RenderVersion++;
            }
        }
    }

    public string UnitSuffix => UnitConverter.UnitSuffix(Unit);

    public PrintWorkflowMode WorkflowMode
    {
        get => _workflowMode;
        set
        {
            if (_workflowMode != value)
            {
                _workflowMode = value;
                if (value == PrintWorkflowMode.A4Collage)
                {
                    if (_editDebounceTimer.IsEnabled) RefreshActivePreviewBitmap();
                    if (IsCropMode) IsCropMode = false;
                    _isEditingItemFromCollage = false;
                    if (_selectedInspectorTab == 1)
                    {
                        SelectedInspectorTab = 0;
                    }
                    if (SelectedItem is null)
                    {
                        if (_selectedCollageTileKey is not null)
                        {
                            _selectedCollageTileKey = null;
                            OnPropertyChanged(nameof(SelectedCollageTileKey));
                        }
                    }
                    else
                    {
                        string expectedPrefix = $"{SelectedItem.Id}#";
                        if (string.IsNullOrEmpty(_selectedCollageTileKey) ||
                            !_selectedCollageTileKey.StartsWith(expectedPrefix, StringComparison.Ordinal))
                        {
                            _selectedCollageTileKey = $"{SelectedItem.Id}#0";
                            OnPropertyChanged(nameof(SelectedCollageTileKey));
                        }
                    }
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsIndividualMode));
                OnPropertyChanged(nameof(IsCollageMode));
                OnPropertyChanged(nameof(PageTabLabel));
                OnPropertyChanged(nameof(InspectorTabColumns));
                OnPropertyChanged(nameof(IsEditingItemFromCollage));
                OnPropertyChanged(nameof(EditingFromCollageBannerText));
                OnPropertyChanged(nameof(IsClippedByPrinterMargin));
                OnPropertyChanged(nameof(ClipWarningText));
                OnPropertyChanged(nameof(ShowEmptyCanvasPrompt));
                OnPropertyChanged(nameof(ShowEmptyCollagePrompt));
                OnPropertyChanged(nameof(IsSelectedItemExcludedFromCollage));
                OnPropertyChanged(nameof(IsNotFitToPrintable));
                OnPropertyChanged(nameof(PrintButtonLabel));
                OnPropertyChanged(nameof(HasManualCollageOffsets));
                RecalculatePreview();
                if (value == PrintWorkflowMode.A4Collage && SelectedItem is not null)
                {
                    if (FindCollagePlacement(_selectedCollageTileKey) is null)
                    {
                        var fallback = _collageResult.Pages
                            .SelectMany(p => p.Placements)
                            .FirstOrDefault(pl => string.Equals(pl.Item.Id, SelectedItem.Id, StringComparison.Ordinal));
                        if (fallback is not null && !string.Equals(_selectedCollageTileKey, fallback.TileKey, StringComparison.Ordinal))
                        {
                            _selectedCollageTileKey = fallback.TileKey;
                            OnPropertyChanged(nameof(SelectedCollageTileKey));
                            OnPropertyChanged(nameof(CollageItemOffsetXDisplay));
                            OnPropertyChanged(nameof(CollageItemOffsetYDisplay));
                            OnPropertyChanged(nameof(IsCollageTileOffsetModified));
                            OnPropertyChanged(nameof(PreflightImageText));
                            OnPropertyChanged(nameof(PreflightDpiText));
                            OnPropertyChanged(nameof(PreflightDpiLevel));
                        }
                    }
                    JumpToCollagePageContaining(_selectedCollageTileKey, SelectedItem.Id);
                }
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string PageTabLabel => IsCollageMode ? "Collage Sheet" : "Page";
    public int InspectorTabColumns => IsCollageMode ? 2 : 3;

    public bool IsEditingItemFromCollage
    {
        get => _isEditingItemFromCollage && IsIndividualMode;
        private set
        {
            if (_isEditingItemFromCollage != value)
            {
                _isEditingItemFromCollage = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(EditingFromCollageBannerText));
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string EditingFromCollageBannerText => SelectedItem is not null
        ? $"Editing \"{SelectedItem.DisplayName}\" — crop, rotation, flip & color edits update your {CollageSheetDisplayName} collage"
        : "Editing single image";

    public bool IsIndividualMode
    {
        get => WorkflowMode == PrintWorkflowMode.Individual;
        set { if (value) WorkflowMode = PrintWorkflowMode.Individual; }
    }

    public bool IsCollageMode
    {
        get => WorkflowMode == PrintWorkflowMode.A4Collage;
        set { if (value) WorkflowMode = PrintWorkflowMode.A4Collage; }
    }

    public PrintScopeMode PrintScope
    {
        get => _printScope;
        set { _printScope = value; OnPropertyChanged(); }
    }

    public int SelectedInspectorTab
    {
        get => _selectedInspectorTab;
        set
        {
            int clamped = Math.Clamp(value, 0, 2);
            if (clamped == 1 && IsCollageMode) clamped = 0;
            if (_selectedInspectorTab != clamped)
            {
                _selectedInspectorTab = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsPageTabSelected));
                OnPropertyChanged(nameof(IsImageTabSelected));
                OnPropertyChanged(nameof(IsPrinterTabSelected));
            }
        }
    }

    public bool IsPageTabSelected
    {
        get => SelectedInspectorTab == 0;
        set { if (value) SelectedInspectorTab = 0; }
    }

    public bool IsImageTabSelected
    {
        get => SelectedInspectorTab == 1;
        set { if (value) SelectedInspectorTab = 1; }
    }

    public bool IsPrinterTabSelected
    {
        get => SelectedInspectorTab == 2;
        set { if (value) SelectedInspectorTab = 2; }
    }

    public bool HasQueueItems => QueueItems.Count > 0;
    public bool IsQueueEmpty => QueueItems.Count == 0;

    public string QueueHeaderSummary
    {
        get
        {
            int total = QueueItems.Count;
            if (total == 0) return "0 items";
            int checkedCount = QueueItems.Count(q => q.IsSelected);
            return $"{total} item{(total == 1 ? "" : "s")} · {checkedCount} checked";
        }
    }

    public bool ShowEmptyCanvasPrompt => IsIndividualMode && !HasSelectedItem;
    public bool ShowEmptyCollagePrompt => IsCollageMode && CollagePageCount == 0;

    public string ActivePrinterShortName => string.IsNullOrWhiteSpace(SelectedPrinter) ? "No printer selected" : SelectedPrinter;

    public string? SelectedPrinter
    {
        get => _selectedPrinter;
        set
        {
            if (_selectedPrinter != value)
            {
                _selectedPrinter = value;
                _settings.LastPrinterName = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ActivePrinterShortName));
                LoadSelectedPrinterCapabilities();
                SaveSettings();
            }
        }
    }

    public string? SelectedPaperSource
    {
        get => _selectedPaperSource;
        set
        {
            _selectedPaperSource = value;
            if (!string.IsNullOrWhiteSpace(SelectedPrinter) && !string.IsNullOrWhiteSpace(value))
            {
                _settings.LastPaperSourcePerPrinter[SelectedPrinter] = value;
                SaveSettings();
            }
            OnPropertyChanged();
        }
    }

    public string? SelectedResolution
    {
        get => _selectedResolution;
        set { _selectedResolution = value; OnPropertyChanged(); }
    }

    public int GlobalCopies
    {
        get => _globalCopies;
        set { _globalCopies = Math.Clamp(value, 1, 999); OnPropertyChanged(); }
    }

    public ColorRenderMode GlobalColorMode
    {
        get => _globalColorMode;
        set
        {
            if (_globalColorMode != value)
            {
                _globalColorMode = value;
                OnPropertyChanged();
                foreach (var q in QueueItems)
                {
                    q.InvalidatePreviewCache();
                }
                RefreshActivePreviewBitmap();
                if (SelectedItem is null)
                {
                    RenderVersion++;
                }
            }
        }
    }

    public bool EnableA4CompatibilityFallback
    {
        get => _enableA4CompatibilityFallback;
        set { _enableA4CompatibilityFallback = value; OnPropertyChanged(); }
    }

    public TrayFeedAlignment CompatibilityTrayAlignment
    {
        get => _compatibilityTrayAlignment;
        set { _compatibilityTrayAlignment = value; OnPropertyChanged(); }
    }

    public QueueItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (_selectedItem != value)
            {
                _selectedItem = value;
                IsCropMode = false;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSelectedItem));
                OnPropertyChanged(nameof(ShowEmptyCanvasPrompt));
                OnPropertyChanged(nameof(IsSelectedItemExcludedFromCollage));
                OnPropertyChanged(nameof(IsNotFitToPrintable));
                OnPropertyChanged(nameof(EditingFromCollageBannerText));
                if (IsCollageMode)
                {
                    if (value is not null)
                    {
                        _selectedCollageTileKey = $"{value.Id}#0";
                        OnPropertyChanged(nameof(SelectedCollageTileKey));
                        JumpToCollagePageContaining(_selectedCollageTileKey, value.Id);
                    }
                    else if (_selectedCollageTileKey is not null)
                    {
                        _selectedCollageTileKey = null;
                        OnPropertyChanged(nameof(SelectedCollageTileKey));
                    }
                }
                SyncInspectorFromSelectedItem();
                RefreshActivePreviewBitmap();
                RecalculatePreview();
            }
        }
    }

    public bool HasSelectedItem => SelectedItem is not null;

    public PaperSizeSpec? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (_selectedPreset != value)
            {
                _selectedPreset = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSelectedPresetFavorite));
                OnPropertyChanged(nameof(FavoriteToggleTooltip));
                if (!_suppressUpdates && value is not null)
                {
                    ApplyPreset(value);
                }
            }
        }
    }

    public bool IsSelectedPresetFavorite =>
        SelectedPreset is not null &&
        _settings.FavoritePresetIds.Contains(SelectedPreset.Id, StringComparer.OrdinalIgnoreCase);

    public string FavoriteToggleTooltip => IsSelectedPresetFavorite ? "Remove from Favorites" : "Add to Favorites";

    public double PaperWidthDisplay
    {
        get => _paperWidthDisplay;
        set
        {
            double mm = Math.Max(5.0, UnitConverter.ToMm(value, Unit));
            double clamped = UnitConverter.RoundForUnit(mm, Unit);
            if (Math.Abs(_paperWidthDisplay - clamped) > 0.0001)
            {
                _paperWidthDisplay = clamped;
                OnPropertyChanged();
                if (!_suppressUpdates) OnManualPaperDimensionChanged();
            }
        }
    }

    public double PaperHeightDisplay
    {
        get => _paperHeightDisplay;
        set
        {
            double mm = Math.Max(5.0, UnitConverter.ToMm(value, Unit));
            double clamped = UnitConverter.RoundForUnit(mm, Unit);
            if (Math.Abs(_paperHeightDisplay - clamped) > 0.0001)
            {
                _paperHeightDisplay = clamped;
                OnPropertyChanged();
                if (!_suppressUpdates) OnManualPaperDimensionChanged();
            }
        }
    }

    public bool IsTemporarySize
    {
        get => _isTemporarySize;
        set
        {
            _isTemporarySize = value;
            OnPropertyChanged();
            if (SelectedItem is not null)
            {
                SelectedItem.Model.PaperSize.IsTemporary = value;
                if (value) SelectedItem.Model.PaperSize.Name = "Temporary";
            }
        }
    }

    public PresetSuggestion? NearestSuggestion
    {
        get => _nearestSuggestion;
        private set { _nearestSuggestion = value; OnPropertyChanged(); }
    }

    public PresetSuggestion? NearestPrinterForm
    {
        get => _nearestPrinterForm;
        private set { _nearestPrinterForm = value; OnPropertyChanged(); }
    }

    public string FormStatusMessage
    {
        get => _formStatusMessage;
        private set { _formStatusMessage = value; OnPropertyChanged(); }
    }

    // Unified Page Margin (shared across Individual & A4 Collage; displayed in active Unit, stored in exact mm)
    public bool MarginUniform
    {
        get => _marginUniform;
        set
        {
            _marginUniform = value;
            OnPropertyChanged();
            if (value)
            {
                _marginRightMm = _marginBottomMm = _marginLeftMm = _marginTopMm;
                OnPropertyChanged(nameof(MarginRight));
                OnPropertyChanged(nameof(MarginBottom));
                OnPropertyChanged(nameof(MarginLeft));
            }
            PersistPageMarginAndRecalc();
        }
    }

    public double MarginTop
    {
        get => UnitConverter.RoundForUnit(_marginTopMm, Unit);
        set
        {
            double mm = Math.Clamp(UnitConverter.ToMm(value, Unit), 0, 100);
            _marginTopMm = Math.Round(mm, 2);
            if (_marginUniform)
            {
                _marginRightMm = _marginBottomMm = _marginLeftMm = _marginTopMm;
                OnPropertyChanged(nameof(MarginRight));
                OnPropertyChanged(nameof(MarginBottom));
                OnPropertyChanged(nameof(MarginLeft));
            }
            OnPropertyChanged();
            PersistPageMarginAndRecalc();
        }
    }

    public double MarginRight
    {
        get => UnitConverter.RoundForUnit(_marginRightMm, Unit);
        set { _marginRightMm = Math.Round(Math.Clamp(UnitConverter.ToMm(value, Unit), 0, 100), 2); OnPropertyChanged(); PersistPageMarginAndRecalc(); }
    }

    public double MarginBottom
    {
        get => UnitConverter.RoundForUnit(_marginBottomMm, Unit);
        set { _marginBottomMm = Math.Round(Math.Clamp(UnitConverter.ToMm(value, Unit), 0, 100), 2); OnPropertyChanged(); PersistPageMarginAndRecalc(); }
    }

    public double MarginLeft
    {
        get => UnitConverter.RoundForUnit(_marginLeftMm, Unit);
        set { _marginLeftMm = Math.Round(Math.Clamp(UnitConverter.ToMm(value, Unit), 0, 100), 2); OnPropertyChanged(); PersistPageMarginAndRecalc(); }
    }

    public string DetectedPrinterMarginText
    {
        get
        {
            string formatted = FormatMarginForUnit(_detectedPrinterMargin, Unit);
            string suffix = _detectedPrinterMarginWasFallback ? " (default)" : string.Empty;
            return $"Printer printable area margin: {formatted}{suffix}";
        }
    }

    public bool IsMarginBelowPrinterPrintableArea => BuildPageMargin().IsBelow(_detectedPrinterMargin);

    public string MarginBelowPrinterWarningText
    {
        get
        {
            var sides = BuildPageMargin().GetSidesBelow(_detectedPrinterMargin);
            if (sides.Count == 0) return string.Empty;

            string minText = FormatMarginForUnit(_detectedPrinterMargin, Unit);
            string fallbackNote = _detectedPrinterMarginWasFallback ? " default" : string.Empty;
            string sideScope = sides.Count == 4
                ? "Entered margin"
                : $"Margin ({string.Join(", ", sides)})";
            string edgeNoun = sides.Count switch
            {
                1 => "that edge",
                4 => "the edges",
                _ => "those edges"
            };

            return $"⚠ {sideScope} is less than the printer's printable area ({minText}{fallbackNote}). Content near {edgeNoun} may be clipped when printed.";
        }
    }

    // Layout
    public PaperOrientationMode OrientationMode
    {
        get => _orientationMode;
        set
        {
            _orientationMode = value;
            if (SelectedItem is not null) SelectedItem.Model.Layout.OrientationMode = value;
            OnPropertyChanged();
            RecalculatePreview();
        }
    }

    public ImageScalingMode ScalingMode
    {
        get => _scalingMode;
        set
        {
            _scalingMode = value;
            if (SelectedItem is not null)
            {
                SelectedItem.Model.Layout.ScalingMode = value;
                if (value == ImageScalingMode.Custom && _activeLayout is not null && !SelectedItem.Model.Layout.CustomWidthMm.HasValue)
                {
                    _customWidthMm = Math.Round(_activeLayout.ImageDrawRectMm.Width, 1);
                    _customHeightMm = Math.Round(_activeLayout.ImageDrawRectMm.Height, 1);
                    SelectedItem.Model.Layout.CustomWidthMm = _customWidthMm;
                    SelectedItem.Model.Layout.CustomHeightMm = _customHeightMm;
                    OnPropertyChanged(nameof(CustomWidthMm));
                    OnPropertyChanged(nameof(CustomHeightMm));
                }
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCustomScaling));
            OnPropertyChanged(nameof(IsNotFitToPrintable));
            RecalculatePreview();
        }
    }

    public bool IsCustomScaling => ScalingMode == ImageScalingMode.Custom;
    public bool IsNotFitToPrintable => IsIndividualMode && HasSelectedItem && ScalingMode != ImageScalingMode.FitToPrintable;
    public bool IsScaleModified => Math.Abs(ScalePercent - 100.0) > 0.4;
    public bool IsBrightnessModified => Math.Abs(Brightness) > 0.1;
    public bool IsContrastModified => Math.Abs(Contrast) > 0.1;
    public bool IsOffsetModified => Math.Abs(_offsetXMm) > 0.05 || Math.Abs(_offsetYMm) > 0.05;

    public double ScalePercent
    {
        get => _scalePercent;
        set
        {
            double v = Math.Round(Math.Clamp(value, 10, 400), 1);
            _scalePercent = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsScaleModified));
            if (!_suppressUpdates && SelectedItem is not null)
            {
                SelectedItem.Model.Layout.ScalingMode = ImageScalingMode.Custom;
                SelectedItem.Model.Layout.ScalePercent = v;
                SelectedItem.Model.Layout.CustomWidthMm = null;
                SelectedItem.Model.Layout.CustomHeightMm = null;
                _scalingMode = ImageScalingMode.Custom;
                OnPropertyChanged(nameof(ScalingMode));
                OnPropertyChanged(nameof(IsCustomScaling));
                OnPropertyChanged(nameof(IsNotFitToPrintable));
                RecalculatePreview();
            }
        }
    }

    public double CustomWidthMm
    {
        get => UnitConverter.RoundForUnit(_customWidthMm, Unit);
        set
        {
            double mm = Math.Round(Math.Clamp(UnitConverter.ToMm(value, Unit), 1, 1000), 2);
            _customWidthMm = mm;
            OnPropertyChanged();
            if (!_suppressUpdates && SelectedItem is not null)
            {
                SelectedItem.Model.Layout.ScalingMode = ImageScalingMode.Custom;
                SelectedItem.Model.Layout.CustomWidthMm = mm;
                if (LockAspectRatio)
                {
                    double h = Math.Round(mm / SelectedItem.Model.GetEffectiveAspectRatio(), 2);
                    _customHeightMm = h;
                    SelectedItem.Model.Layout.CustomHeightMm = h;
                    OnPropertyChanged(nameof(CustomHeightMm));
                }
                else
                {
                    SelectedItem.Model.Layout.CustomHeightMm = _customHeightMm > 0.5 ? _customHeightMm : null;
                }
                _scalingMode = ImageScalingMode.Custom;
                OnPropertyChanged(nameof(ScalingMode));
                OnPropertyChanged(nameof(IsCustomScaling));
                RecalculatePreview();
            }
        }
    }

    public double CustomHeightMm
    {
        get => UnitConverter.RoundForUnit(_customHeightMm, Unit);
        set
        {
            double mm = Math.Round(Math.Clamp(UnitConverter.ToMm(value, Unit), 1, 1000), 2);
            _customHeightMm = mm;
            OnPropertyChanged();
            if (!_suppressUpdates && SelectedItem is not null)
            {
                SelectedItem.Model.Layout.ScalingMode = ImageScalingMode.Custom;
                SelectedItem.Model.Layout.CustomHeightMm = mm;
                if (LockAspectRatio)
                {
                    double w = Math.Round(mm * SelectedItem.Model.GetEffectiveAspectRatio(), 2);
                    _customWidthMm = w;
                    SelectedItem.Model.Layout.CustomWidthMm = w;
                    OnPropertyChanged(nameof(CustomWidthMm));
                }
                else
                {
                    SelectedItem.Model.Layout.CustomWidthMm = _customWidthMm > 0.5 ? _customWidthMm : null;
                }
                _scalingMode = ImageScalingMode.Custom;
                OnPropertyChanged(nameof(ScalingMode));
                OnPropertyChanged(nameof(IsCustomScaling));
                RecalculatePreview();
            }
        }
    }

    public bool LockAspectRatio
    {
        get => _lockAspectRatio;
        set
        {
            _lockAspectRatio = value;
            if (SelectedItem is not null) SelectedItem.Model.Layout.LockAspectRatio = value;
            OnPropertyChanged();
            RecalculatePreview();
        }
    }

    public ContentAlignment9 Alignment
    {
        get => _alignment;
        set
        {
            _alignment = value;
            if (SelectedItem is not null) SelectedItem.Model.Layout.Alignment = value;
            OnPropertyChanged();
            RecalculatePreview();
        }
    }

    public double OffsetXMm
    {
        get => UnitConverter.RoundForUnit(_offsetXMm, Unit);
        set
        {
            _offsetXMm = Math.Round(UnitConverter.ToMm(value, Unit), 2);
            if (SelectedItem is not null) SelectedItem.Model.Layout.OffsetXMm = _offsetXMm;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsOffsetModified));
            RecalculatePreview();
        }
    }

    public double OffsetYMm
    {
        get => UnitConverter.RoundForUnit(_offsetYMm, Unit);
        set
        {
            _offsetYMm = Math.Round(UnitConverter.ToMm(value, Unit), 2);
            if (SelectedItem is not null) SelectedItem.Model.Layout.OffsetYMm = _offsetYMm;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsOffsetModified));
            RecalculatePreview();
        }
    }

    public int ItemCopies
    {
        get => _itemCopies;
        set
        {
            int c = Math.Clamp(value, 1, 999);
            _itemCopies = c;
            if (SelectedItem is not null) SelectedItem.Copies = c;
            OnPropertyChanged();
            if (WorkflowMode == PrintWorkflowMode.A4Collage) RecalculatePreview();
        }
    }

    // Edits
    public double Brightness
    {
        get => _brightness;
        set
        {
            _brightness = Math.Clamp(value, -100, 100);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsBrightnessModified));
            if (!_suppressUpdates && SelectedItem is not null)
            {
                SelectedItem.Model.Edits.Brightness = _brightness;
                SchedulePreviewBitmapRefresh();
            }
        }
    }

    public double Contrast
    {
        get => _contrast;
        set
        {
            _contrast = Math.Clamp(value, -100, 100);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsContrastModified));
            if (!_suppressUpdates && SelectedItem is not null)
            {
                SelectedItem.Model.Edits.Contrast = _contrast;
                SchedulePreviewBitmapRefresh();
            }
        }
    }

    public ColorRenderMode ItemColorMode
    {
        get => _itemColorMode;
        set
        {
            _itemColorMode = value;
            OnPropertyChanged();
            if (!_suppressUpdates && SelectedItem is not null)
            {
                SelectedItem.Model.Edits.ColorMode = value;
                RefreshActivePreviewBitmap();
            }
        }
    }

    public bool IsCropMode
    {
        get => _isCropMode;
        set
        {
            if (_isCropMode != value)
            {
                _isCropMode = value;
                OnPropertyChanged();
                RefreshActivePreviewBitmap();
                if (!value)
                {
                    RecalculatePreview();
                }
                else
                {
                    RenderVersion++;
                }
            }
        }
    }

    public bool IsPrinting
    {
        get => _isPrinting;
        private set
        {
            if (_isPrinting != value)
            {
                _isPrinting = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PrintButtonLabel));
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string PrintButtonLabel
    {
        get
        {
            if (IsPrinting) return "Printing...";
            if (IsCollageMode && CollagePageCount > 0) return $"Print {CollageSheetShortName} ({CollagePageCount}p)";
            if (IsCollageMode) return $"Print {CollageSheetShortName}";
            return "Print";
        }
    }

    // Collage Options
    public PaperSizeSpec? SelectedCollageSheetPreset
    {
        get => _selectedCollageSheetPreset;
        set
        {
            if (_selectedCollageSheetPreset != value)
            {
                _selectedCollageSheetPreset = value;
                OnPropertyChanged();
                if (!_suppressUpdates && value is not null)
                {
                    ApplyCollageSheetPreset(value);
                }
            }
        }
    }

    public string CollageSheetDisplayName => _settings.CollageSettings.DisplaySheetName;
    private string CollageSheetShortName => CollageSheetDisplayName.Length <= 12 ? CollageSheetDisplayName : "Collage";
    public string CollageSheetOrientationLabel =>
        _settings.CollageSettings.SheetWidthMm > _settings.CollageSettings.SheetHeightMm ? "Landscape" : "Portrait";
    public string CollageSheetDimensionsText =>
        $"{UnitConverter.Format(_settings.CollageSettings.SheetWidthMm, Unit)} × {UnitConverter.Format(_settings.CollageSettings.SheetHeightMm, Unit)}";
    public string CollageSheetActiveSummary => $"{CollageSheetDimensionsText} · {CollageSheetOrientationLabel}";
    public bool IsSelectedCollageSheetCustom => _selectedCollageSheetPreset is not null && !_selectedCollageSheetPreset.IsBuiltIn;
    public string SelectedCollageItemName => SelectedItem?.DisplayName ?? "No image selected";

    public bool IsSelectedItemExcludedFromCollage =>
        IsCollageMode &&
        SelectedItem is not null &&
        !SelectedItem.IsSelected &&
        QueueItems.Any(q => q.IsSelected);

    private string? ActiveCollageTileKey =>
        !string.IsNullOrEmpty(_selectedCollageTileKey)
            ? _selectedCollageTileKey
            : (SelectedItem is not null ? $"{SelectedItem.Id}#0" : null);

    public bool IsCollageScaleModified =>
        SelectedItem is not null &&
        Math.Abs(_collageItemScalePercent - CollageItemLayout.DefaultScalePercent) > 0.4;

    public double CollageItemScalePercent
    {
        get => _collageItemScalePercent;
        set
        {
            double v = Math.Round(Math.Clamp(value, CollageItemLayout.MinScalePercent, CollageItemLayout.MaxScalePercent), 1);
            _collageItemScalePercent = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCollageScaleModified));
            if (!_suppressUpdates && SelectedItem is not null)
            {
                SelectedItem.Model.CollageLayout.ScalePercent = v;
                SelectedItem.NotifyMetadataChanged();
                RecalculatePreview();
            }
        }
    }

    public double CollageItemWidthDisplay
    {
        get => UnitConverter.RoundForUnit(_collageItemWidthMm, Unit);
        set
        {
            if (_suppressUpdates || SelectedItem is null) return;
            double mm = Math.Max(1.0, UnitConverter.ToMm(value, Unit));
            var (baseW, _) = CollagePacker.GetContainerFitBase(SelectedItem.Model, _settings.CollageSettings, BuildPageMargin());
            if (baseW > 0.01)
            {
                CollageItemScalePercent = (mm / baseW) * 100.0;
            }
        }
    }

    public double CollageItemHeightDisplay
    {
        get => UnitConverter.RoundForUnit(_collageItemHeightMm, Unit);
        set
        {
            if (_suppressUpdates || SelectedItem is null) return;
            double mm = Math.Max(1.0, UnitConverter.ToMm(value, Unit));
            var (_, baseH) = CollagePacker.GetContainerFitBase(SelectedItem.Model, _settings.CollageSettings, BuildPageMargin());
            if (baseH > 0.01)
            {
                CollageItemScalePercent = (mm / baseH) * 100.0;
            }
        }
    }

    public double CollageItemOffsetXDisplay
    {
        get
        {
            string? key = ActiveCollageTileKey;
            if (string.IsNullOrEmpty(key)) return 0.0;
            return UnitConverter.RoundForUnit(CollageOffsetLookup(key).X, Unit);
        }
        set
        {
            if (_suppressUpdates) return;
            string? key = ActiveCollageTileKey;
            if (string.IsNullOrEmpty(key)) return;
            if (!IsCollageMoveUnlocked) IsCollageMoveUnlocked = true;
            var cur = CollageOffsetLookup(key);
            double xMm = Math.Round(UnitConverter.ToMm(value, Unit), 1);
            OnCollageTileDragged(key, xMm, cur.Y);
        }
    }

    public double CollageItemOffsetYDisplay
    {
        get
        {
            string? key = ActiveCollageTileKey;
            if (string.IsNullOrEmpty(key)) return 0.0;
            return UnitConverter.RoundForUnit(CollageOffsetLookup(key).Y, Unit);
        }
        set
        {
            if (_suppressUpdates) return;
            string? key = ActiveCollageTileKey;
            if (string.IsNullOrEmpty(key)) return;
            if (!IsCollageMoveUnlocked) IsCollageMoveUnlocked = true;
            var cur = CollageOffsetLookup(key);
            double yMm = Math.Round(UnitConverter.ToMm(value, Unit), 1);
            OnCollageTileDragged(key, cur.X, yMm);
        }
    }

    public bool IsCollageTileOffsetModified
    {
        get
        {
            string? key = ActiveCollageTileKey;
            if (string.IsNullOrEmpty(key)) return false;
            if (_settings.CollageSettings.ManualOffsets.TryGetValue(key, out var off) && off.IsNonZero)
            {
                return true;
            }
            var cur = CollageOffsetLookup(key);
            return Math.Abs(cur.X) > 0.05 || Math.Abs(cur.Y) > 0.05;
        }
    }

    public double CollageGapMm
    {
        get => UnitConverter.RoundForUnit(_settings.CollageSettings.GapMm, Unit);
        set
        {
            _settings.CollageSettings.GapMm = Math.Round(Math.Clamp(UnitConverter.ToMm(value, Unit), 0, 20), 2);
            SaveSettings();
            OnPropertyChanged();
            RecalculatePreview();
        }
    }

    public bool CollageShowCutLines
    {
        get => _settings.CollageSettings.ShowCutLines;
        set
        {
            _settings.CollageSettings.ShowCutLines = value;
            SaveSettings();
            OnPropertyChanged();
            RenderVersion++;
        }
    }

    public bool CollageAutoRotate
    {
        get => _settings.CollageSettings.AutoRotate;
        set
        {
            _settings.CollageSettings.AutoRotate = value;
            SaveSettings();
            OnPropertyChanged();
            RecalculatePreview();
        }
    }

    public bool IsCollageMoveUnlocked
    {
        get => _isCollageMoveUnlocked;
        set
        {
            if (_isCollageMoveUnlocked != value)
            {
                _isCollageMoveUnlocked = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CollageLockLabel));
                OnPropertyChanged(nameof(CollageLockTooltip));
                StatusMessage = value
                    ? $"Free positioning unlocked — drag images on the {CollageSheetDisplayName} sheet (or use arrow keys) to adjust placement."
                    : "Auto-Fit positioning locked. Double-click any image to edit it individually.";
                RenderVersion++;
            }
        }
    }

    public string CollageLockLabel => IsCollageMoveUnlocked ? "Free Move" : "Auto-Fit";

    public string CollageLockTooltip => IsCollageMoveUnlocked
        ? $"Free Move unlocked — drag images on the {CollageSheetDisplayName} sheet. Click to lock."
        : $"Auto-Fit locked — click to unlock and manually reposition images on the {CollageSheetDisplayName} sheet.";

    public bool HasManualCollageOffsets =>
        _settings.CollageSettings.ManualOffsets.Values.Any(o => o.IsNonZero);

    public string? SelectedCollageTileKey
    {
        get => _selectedCollageTileKey;
        set
        {
            if (!string.Equals(_selectedCollageTileKey, value, StringComparison.Ordinal))
            {
                _selectedCollageTileKey = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CollageItemOffsetXDisplay));
                OnPropertyChanged(nameof(CollageItemOffsetYDisplay));
                OnPropertyChanged(nameof(IsCollageTileOffsetModified));
                OnPropertyChanged(nameof(PreflightImageText));
                OnPropertyChanged(nameof(PreflightDpiText));
                OnPropertyChanged(nameof(PreflightDpiLevel));
                RelayCommand.RaiseCanExecuteChanged();
                RenderVersion++;
            }
        }
    }

    public int CollagePageIndex
    {
        get => _collagePageIndex;
        set
        {
            _collagePageIndex = Math.Clamp(value, 0, Math.Max(0, CollagePageCount - 1));
            OnPropertyChanged();
            OnPropertyChanged(nameof(ActiveCollagePage));
            OnPropertyChanged(nameof(CollagePageLabel));
            OnPropertyChanged(nameof(IsClippedByPrinterMargin));
            OnPropertyChanged(nameof(ClipWarningText));
            RenderVersion++;
        }
    }

    public int CollagePageCount => _collageResult.Pages.Count;
    public CollagePage? ActiveCollagePage => _collageResult.Pages.Count > 0 && _collagePageIndex < _collageResult.Pages.Count
        ? _collageResult.Pages[_collagePageIndex]
        : null;

    public string CollageSummaryText => _collageResult.TotalItemsPlaced == 0
        ? $"Select images to build a {CollageSheetDisplayName} collage."
        : $"Packed {_collageResult.TotalItemsPlaced} item(s) onto {_collageResult.Pages.Count} {CollageSheetDisplayName} page(s).";

    public string CollagePageLabel => CollagePageCount == 0
        ? "Page 0 of 0"
        : $"Page {CollagePageIndex + 1} of {CollagePageCount}  ({_collageResult.Pages[CollagePageIndex].Placements.Count} item(s))";

    // Preview readouts
    public LayoutResult? ActiveLayout
    {
        get => _activeLayout;
        private set
        {
            _activeLayout = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsClippedByPrinterMargin));
            OnPropertyChanged(nameof(PreviewDimensionBadge));
            OnPropertyChanged(nameof(ClipWarningText));
            OnPropertyChanged(nameof(PreflightPaperText));
            OnPropertyChanged(nameof(PreflightImageText));
            OnPropertyChanged(nameof(PreflightDpiText));
            OnPropertyChanged(nameof(PreflightDpiLevel));
        }
    }

    public ImageSource? ActiveImage
    {
        get => _activeImage;
        private set { _activeImage = value; OnPropertyChanged(); }
    }

    public bool IsClippedByPrinterMargin => WorkflowMode == PrintWorkflowMode.A4Collage
        ? (ActiveCollagePage?.IsClippedByPrinterMargin ?? false)
        : (_activeLayout?.IsClippedByPrinterMargin ?? false);

    public string PreviewDimensionBadge
    {
        get
        {
            if (WorkflowMode == PrintWorkflowMode.A4Collage)
            {
                return $"{CollageSheetDisplayName} ({CollageSheetDimensionsText} · {CollageSheetOrientationLabel}) • {CollageSummaryText}";
            }
            if (_activeLayout is null) return "No image selected";

            string orient = _activeLayout.IsLandscapePaper ? "Landscape" : "Portrait";
            string paperText = $"Paper: {UnitConverter.Format(_activeLayout.PaperRectMm.Width, Unit)} × {UnitConverter.Format(_activeLayout.PaperRectMm.Height, Unit)} ({orient})";
            string imageText = $"Image: {UnitConverter.Format(_activeLayout.ImageDrawRectMm.Width, Unit)} × {UnitConverter.Format(_activeLayout.ImageDrawRectMm.Height, Unit)}";

            string dpiText = string.Empty;
            if (SelectedItem is not null && _activeLayout.ImageDrawRectMm.Width > 0.5 && _activeLayout.ImageDrawRectMm.Height > 0.5)
            {
                var (effPxW, effPxH) = SelectedItem.Model.GetEffectiveSourcePixels();
                var sub = _activeLayout.SourceCropSubRect.Clamp(0.01);
                double usedPxW = effPxW * sub.Width;
                double usedPxH = effPxH * sub.Height;
                double dpiX = usedPxW * UnitConverter.MmPerInch / _activeLayout.ImageDrawRectMm.Width;
                double dpiY = usedPxH * UnitConverter.MmPerInch / _activeLayout.ImageDrawRectMm.Height;
                int effDpi = (int)Math.Round(Math.Min(dpiX, dpiY));
                dpiText = $"  |  ~{effDpi} DPI";
            }

            if (_activeLayout.IsClippedByPrinterMargin && !_activeLayout.VisiblePrintedRectMm.IsEmpty)
            {
                string printedText = $"  |  Printable: {UnitConverter.Format(_activeLayout.VisiblePrintedRectMm.Width, Unit)} × {UnitConverter.Format(_activeLayout.VisiblePrintedRectMm.Height, Unit)}";
                return $"{paperText}  |  {imageText}{printedText}{dpiText}";
            }

            return $"{paperText}  |  {imageText}{dpiText}";
        }
    }

    public string PreflightPaperText
    {
        get
        {
            if (IsCollageMode)
                return $"{CollageSheetDisplayName} · {CollageSheetDimensionsText} · {CollageSheetOrientationLabel}";
            if (_activeLayout is null) return string.Empty;
            string orient = _activeLayout.IsLandscapePaper ? "Landscape" : "Portrait";
            return $"{UnitConverter.Format(_activeLayout.PaperRectMm.Width, Unit)} × {UnitConverter.Format(_activeLayout.PaperRectMm.Height, Unit)} · {orient}";
        }
    }

    public string PreflightImageText
    {
        get
        {
            if (IsCollageMode)
            {
                var placement = FindSelectedCollagePlacement();
                if (placement is null) return string.Empty;
                return $"{UnitConverter.Format(placement.ImageRectMm.Width, Unit)} × {UnitConverter.Format(placement.ImageRectMm.Height, Unit)}";
            }
            if (SelectedItem is null || _activeLayout is null) return string.Empty;
            return $"{UnitConverter.Format(_activeLayout.ImageDrawRectMm.Width, Unit)} × {UnitConverter.Format(_activeLayout.ImageDrawRectMm.Height, Unit)}";
        }
    }

    private int ComputeEffectiveDpi()
    {
        if (IsCollageMode)
        {
            var placement = FindSelectedCollagePlacement();
            return placement is not null ? CollagePacker.ComputePlacementEffectiveDpi(placement) : 0;
        }
        if (SelectedItem is null || _activeLayout is null) return 0;
        if (_activeLayout.ImageDrawRectMm.Width <= 0.5 || _activeLayout.ImageDrawRectMm.Height <= 0.5) return 0;
        var (effPxW, effPxH) = SelectedItem.Model.GetEffectiveSourcePixels();
        var sub = _activeLayout.SourceCropSubRect.Clamp(0.01);
        double dpiX = (effPxW * sub.Width) * UnitConverter.MmPerInch / _activeLayout.ImageDrawRectMm.Width;
        double dpiY = (effPxH * sub.Height) * UnitConverter.MmPerInch / _activeLayout.ImageDrawRectMm.Height;
        return (int)Math.Round(Math.Min(dpiX, dpiY));
    }

    public string PreflightDpiText
    {
        get
        {
            int dpi = ComputeEffectiveDpi();
            if (dpi <= 0) return string.Empty;
            string quality = dpi >= 250 ? "Sharp" : dpi >= 150 ? "Fair" : "Low";
            return $"{dpi} DPI · {quality}";
        }
    }

    public string PreflightDpiLevel
    {
        get
        {
            int dpi = ComputeEffectiveDpi();
            if (dpi <= 0) return "None";
            return dpi >= 250 ? "Good" : dpi >= 150 ? "Medium" : "Low";
        }
    }

    public string ClipWarningText
    {
        get
        {
            if (!IsClippedByPrinterMargin) return string.Empty;

            if (WorkflowMode == PrintWorkflowMode.A4Collage)
            {
                return $"Preview dead-zone warning: dimmed edges on this {CollageSheetDisplayName} collage enter the printer's unprintable area. Increase Margin (or click Match Printer) to keep all tiles inside printable bounds.";
            }

            return IsMarginBelowPrinterPrintableArea
                ? "Preview dead-zone warning: dimmed edges enter the printer's unprintable area. Increase Margin (or click Match Printer) and use FitToPrintable to avoid clipping."
                : "Preview dead-zone warning: dimmed edges enter the printer's unprintable area. Choose FitToPrintable in Scaling Mode or recenter the image to keep everything inside printable bounds.";
        }
    }

    public double ZoomFactor
    {
        get => _zoomFactor;
        set { _zoomFactor = Math.Clamp(value, 0.25, 4.5); OnPropertyChanged(); OnPropertyChanged(nameof(ZoomLabel)); }
    }

    public string ZoomLabel => $"{Math.Round(ZoomFactor * 100)}%";

    public int RenderVersion
    {
        get => _renderVersion;
        private set { _renderVersion = value; OnPropertyChanged(); }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set { _statusMessage = value; OnPropertyChanged(); }
    }

    public string DiagnosticsLogText
    {
        get => _diagnosticsLogText;
        private set { _diagnosticsLogText = value; OnPropertyChanged(); }
    }

    #endregion

    #region Actions

    public void AddImageFiles(IEnumerable<string> paths)
    {
        int added = 0;
        var defaultPaper = GetCurrentPaperSpecMm();

        foreach (string path in paths)
        {
            if (!File.Exists(path) || !ImageProcessor.IsSupportedImageFile(path)) continue;
            try
            {
                var item = ImageProcessor.LoadFromFile(path, defaultPaper);
                var vm = new QueueItemViewModel(item);
                vm.PropertyChanged += OnQueueItemPropertyChanged;
                QueueItems.Add(vm);
                SelectedItem ??= vm;
                added++;
            }
            catch (Exception ex)
            {
                StatusMessage = $"Failed to load '{Path.GetFileName(path)}': {ex.Message}";
            }
        }

        if (added > 0)
        {
            StatusMessage = $"Added {added} image(s) to queue.";
            RecalculatePreview();
        }
    }

    private void AddImages()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select images to print",
            Multiselect = true,
            Filter = "Image Files|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.webp|All Files|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            AddImageFiles(dlg.FileNames);
        }
    }

    public void PasteFromClipboard()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList().Cast<string>().ToList();
                AddImageFiles(files);
                return;
            }

            if (Clipboard.ContainsImage())
            {
                var bmpSource = Clipboard.GetImage();
                if (bmpSource is null) return;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bmpSource));
                using var ms = new MemoryStream();
                encoder.Save(ms);

                var item = ImageProcessor.LoadFromBytes(
                    ms.ToArray(),
                    $"Clipboard_{DateTime.Now:HHmmss}.png",
                    GetCurrentPaperSpecMm());

                var vm = new QueueItemViewModel(item);
                vm.PropertyChanged += OnQueueItemPropertyChanged;
                QueueItems.Add(vm);
                SelectedItem = vm;
                StatusMessage = "Pasted image from clipboard.";
                RecalculatePreview();
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Paste failed: {ex.Message}";
        }
    }

    private void RemoveItem(QueueItemViewModel? vm)
    {
        if (vm is null) return;
        int idx = QueueItems.IndexOf(vm);
        if (idx < 0) return;

        vm.PropertyChanged -= OnQueueItemPropertyChanged;
        QueueItems.RemoveAt(idx);
        PruneManualCollageOffsets(vm.Id);
        if (SelectedItem == vm)
        {
            SelectedItem = QueueItems.Count > 0
                ? QueueItems[Math.Min(idx, QueueItems.Count - 1)]
                : null;
        }
        RecalculatePreview();
    }

    private void MoveItem(QueueItemViewModel? vm, int delta)
    {
        if (vm is null) return;
        int idx = QueueItems.IndexOf(vm);
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= QueueItems.Count) return;
        QueueItems.Move(idx, target);
        RecalculatePreview();
    }

    private void ClearQueue()
    {
        foreach (var q in QueueItems) q.PropertyChanged -= OnQueueItemPropertyChanged;
        QueueItems.Clear();
        _settings.CollageSettings.ManualOffsets.Clear();
        _selectedCollageTileKey = null;
        OnPropertyChanged(nameof(SelectedCollageTileKey));
        OnPropertyChanged(nameof(HasManualCollageOffsets));
        SelectedItem = null;
        StatusMessage = "Queue cleared.";
        RecalculatePreview();
    }

    private void PruneManualCollageOffsets(string itemId)
    {
        string prefix = itemId + "#";
        var stale = _settings.CollageSettings.ManualOffsets.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
            .ToList();
        foreach (var k in stale)
        {
            _settings.CollageSettings.ManualOffsets.Remove(k);
        }
        if (_selectedCollageTileKey is not null && _selectedCollageTileKey.StartsWith(prefix, StringComparison.Ordinal))
        {
            _selectedCollageTileKey = null;
            OnPropertyChanged(nameof(SelectedCollageTileKey));
        }
        OnPropertyChanged(nameof(HasManualCollageOffsets));
    }

    public void OnCollageTileSelected(string tileKey, PrintPageItem item)
    {
        SelectedCollageTileKey = tileKey;
        var vm = QueueItems.FirstOrDefault(q => q.Id == item.Id);
        if (vm is not null && SelectedItem != vm)
        {
            SelectedItem = vm;
            // Preserve the exact clicked copy tile key (e.g. copy #1 instead of #0)
            SelectedCollageTileKey = tileKey;
        }
    }

    public void OnCollageTileMovedToPosition(string tileKey, double targetPosXMm, double targetPosYMm)
    {
        if (!IsCollageMoveUnlocked || string.IsNullOrEmpty(tileKey)) return;

        var found = FindCollagePlacementWithPage(tileKey);
        if (found is null) return;
        var (placement, pageIdx) = found.Value;

        double maxX = Math.Max(0.0, _settings.CollageSettings.SheetWidthMm - placement.DestRectMm.Width);
        double maxY = Math.Max(0.0, _settings.CollageSettings.SheetHeightMm - placement.DestRectMm.Height);
        double posX = Math.Round(Math.Clamp(targetPosXMm, 0.0, maxX), 1);
        double posY = Math.Round(Math.Clamp(targetPosYMm, 0.0, maxY), 1);

        _settings.CollageSettings.ManualOffsets[tileKey] = new CollageTileOffset
        {
            OffsetXMm = Math.Round(posX - placement.AutoDestRectMm.X, 1),
            OffsetYMm = Math.Round(posY - placement.AutoDestRectMm.Y, 1),
            PositionXMm = posX,
            PositionYMm = posY,
            PageIndex = pageIdx,
            Rotated90 = placement.Rotated90
        };

        OnPropertyChanged(nameof(HasManualCollageOffsets));
        OnPropertyChanged(nameof(CollageItemOffsetXDisplay));
        OnPropertyChanged(nameof(CollageItemOffsetYDisplay));
        OnPropertyChanged(nameof(IsCollageTileOffsetModified));
        RecalculatePreview();
        RelayCommand.RaiseCanExecuteChanged();
    }

    public void OnCollageTileDragged(string tileKey, double offsetXMm, double offsetYMm)
    {
        if (!IsCollageMoveUnlocked || string.IsNullOrEmpty(tileKey)) return;

        var found = FindCollagePlacementWithPage(tileKey);
        if (found is not null)
        {
            var (placement, pageIdx) = found.Value;
            double oxRaw = Math.Round(offsetXMm, 1);
            double oyRaw = Math.Round(offsetYMm, 1);
            if (Math.Abs(oxRaw) < 0.05 && Math.Abs(oyRaw) < 0.05)
            {
                _settings.CollageSettings.ManualOffsets.Remove(tileKey);
            }
            else
            {
                double maxX = Math.Max(0.0, _settings.CollageSettings.SheetWidthMm - placement.DestRectMm.Width);
                double maxY = Math.Max(0.0, _settings.CollageSettings.SheetHeightMm - placement.DestRectMm.Height);
                double posX = Math.Round(Math.Clamp(placement.AutoDestRectMm.X + oxRaw, 0.0, maxX), 1);
                double posY = Math.Round(Math.Clamp(placement.AutoDestRectMm.Y + oyRaw, 0.0, maxY), 1);
                _settings.CollageSettings.ManualOffsets[tileKey] = new CollageTileOffset
                {
                    OffsetXMm = Math.Round(posX - placement.AutoDestRectMm.X, 1),
                    OffsetYMm = Math.Round(posY - placement.AutoDestRectMm.Y, 1),
                    PositionXMm = posX,
                    PositionYMm = posY,
                    PageIndex = pageIdx,
                    Rotated90 = placement.Rotated90
                };
            }
        }
        else
        {
            double ox = Math.Round(offsetXMm, 1);
            double oy = Math.Round(offsetYMm, 1);
            if (Math.Abs(ox) < 0.05 && Math.Abs(oy) < 0.05)
            {
                _settings.CollageSettings.ManualOffsets.Remove(tileKey);
            }
            else
            {
                _settings.CollageSettings.ManualOffsets[tileKey] = new CollageTileOffset
                {
                    OffsetXMm = ox,
                    OffsetYMm = oy
                };
            }
        }

        OnPropertyChanged(nameof(HasManualCollageOffsets));
        OnPropertyChanged(nameof(CollageItemOffsetXDisplay));
        OnPropertyChanged(nameof(CollageItemOffsetYDisplay));
        OnPropertyChanged(nameof(IsCollageTileOffsetModified));
        RecalculatePreview();
        RelayCommand.RaiseCanExecuteChanged();
    }

    public void OnCollageTileResizeStarted(string tileKey, CollageResizeHandle handle)
    {
        if (string.IsNullOrEmpty(tileKey)) return;
        var found = FindCollagePlacementWithPage(tileKey);
        if (found is null)
        {
            _activeResizeSession = null;
            return;
        }

        var (placement, pageIdx) = found.Value;
        _activeResizeSession = new CollageResizeSession(
            tileKey,
            placement.Item.Id,
            handle,
            pageIdx,
            placement.DestRectMm,
            placement.AutoDestRectMm,
            placement.Rotated90,
            placement.HasManualOffset,
            _collageResult);
    }

    public void OnCollageTileResized(string tileKey, double newScalePercent)
    {
        if (string.IsNullOrEmpty(tileKey)) return;
        int sep = tileKey.IndexOf('#');
        string itemId = sep > 0 ? tileKey[..sep] : tileKey;
        var vm = QueueItems.FirstOrDefault(q => string.Equals(q.Id, itemId, StringComparison.Ordinal));
        if (vm is null) return;

        double clamped = Math.Round(Math.Clamp(newScalePercent, CollageItemLayout.MinScalePercent, CollageItemLayout.MaxScalePercent), 1);
        if (Math.Abs(vm.Model.CollageLayout.ScalePercent - clamped) < 0.05) return;

        if (SelectedItem != vm)
        {
            SelectedItem = vm;
            SelectedCollageTileKey = tileKey;
        }

        vm.Model.CollageLayout.ScalePercent = clamped;
        vm.NotifyMetadataChanged();
        _collageItemScalePercent = clamped;
        OnPropertyChanged(nameof(CollageItemScalePercent));
        OnPropertyChanged(nameof(IsCollageScaleModified));

        if (_activeResizeSession is { } session &&
            string.Equals(session.TileKey, tileKey, StringComparison.Ordinal))
        {
            var pageMargin = BuildPageMargin();
            var (baseW, baseH) = CollagePacker.GetContainerFitBase(vm.Model, _settings.CollageSettings, pageMargin);
            double newUnrotW = Math.Max(1.0, baseW * (clamped / 100.0));
            double newUnrotH = Math.Max(1.0, baseH * (clamped / 100.0));
            var sheetRect = new RectMm(
                0, 0,
                Math.Max(20.0, _settings.CollageSettings.SheetWidthMm),
                Math.Max(20.0, _settings.CollageSettings.SheetHeightMm));

            var (anchoredX, anchoredY, effRot90) = CollagePacker.ComputeAnchoredResizePosition(
                session.StartDestRectMm,
                session.StartRotated90,
                newUnrotW,
                newUnrotH,
                sheetRect,
                session.Handle);

            bool hasExistingPinnedPos =
                _settings.CollageSettings.ManualOffsets.TryGetValue(tileKey, out var existingManual) &&
                existingManual.HasExplicitPosition;

            if (IsCollageMoveUnlocked || hasExistingPinnedPos)
            {
                _settings.CollageSettings.ManualOffsets[tileKey] = new CollageTileOffset
                {
                    OffsetXMm = Math.Round(anchoredX - session.StartAutoDestRectMm.X, 2),
                    OffsetYMm = Math.Round(anchoredY - session.StartAutoDestRectMm.Y, 2),
                    PositionXMm = anchoredX,
                    PositionYMm = anchoredY,
                    PageIndex = session.StartPageIndex,
                    Rotated90 = effRot90
                };
                OnPropertyChanged(nameof(HasManualCollageOffsets));
            }

            ApplyLiveCollageResizePreview(
                session, vm.Model, clamped, baseW, baseH, newUnrotW, newUnrotH,
                anchoredX, anchoredY, effRot90, sheetRect);
            return;
        }

        RecalculatePreview();
    }

    public void OnCollageTileResizeEnded(string tileKey)
    {
        bool hadSession = _activeResizeSession is not null;
        _activeResizeSession = null;
        if (!hadSession) return;

        RecalculatePreview();

        if (!string.IsNullOrEmpty(tileKey))
        {
            if (_settings.CollageSettings.ManualOffsets.TryGetValue(tileKey, out var manual) &&
                manual.HasExplicitPosition &&
                FindCollagePlacement(tileKey) is { } updated)
            {
                manual.OffsetXMm = Math.Round(updated.DestRectMm.X - updated.AutoDestRectMm.X, 2);
                manual.OffsetYMm = Math.Round(updated.DestRectMm.Y - updated.AutoDestRectMm.Y, 2);
            }

            JumpToCollagePageContaining(tileKey, SelectedItem?.Id);
        }

        OnPropertyChanged(nameof(HasManualCollageOffsets));
        OnPropertyChanged(nameof(CollageItemOffsetXDisplay));
        OnPropertyChanged(nameof(CollageItemOffsetYDisplay));
        OnPropertyChanged(nameof(IsCollageTileOffsetModified));
        RelayCommand.RaiseCanExecuteChanged();
    }

    private void ApplyLiveCollageResizePreview(
        CollageResizeSession session,
        PrintPageItem resizedItem,
        double newScalePct,
        double fitBaseW,
        double fitBaseH,
        double newUnrotW,
        double newUnrotH,
        double anchoredX,
        double anchoredY,
        bool anchoredRot90,
        RectMm sheetRect)
    {
        var liveResult = new CollageLayoutResult();
        foreach (var frozenPage in session.FrozenResult.Pages)
        {
            var page = new CollagePage
            {
                PageIndex = frozenPage.PageIndex,
                SheetRectMm = frozenPage.SheetRectMm,
                PrintableRectMm = frozenPage.PrintableRectMm,
                HardwarePrintableRectMm = frozenPage.HardwarePrintableRectMm,
                PageMargin = frozenPage.PageMargin.Clone(),
                PrinterMargin = frozenPage.PrinterMargin.Clone()
            };

            foreach (var pl in frozenPage.Placements)
            {
                if (string.Equals(pl.TileKey, session.TileKey, StringComparison.Ordinal))
                {
                    double drawW = anchoredRot90 ? newUnrotH : newUnrotW;
                    double drawH = anchoredRot90 ? newUnrotW : newUnrotH;
                    var dest = new RectMm(anchoredX, anchoredY, drawW, drawH);
                    page.Placements.Add(new CollagePlacement
                    {
                        TileKey = pl.TileKey,
                        Item = resizedItem,
                        AutoDestRectMm = pl.AutoDestRectMm,
                        DestRectMm = dest,
                        ImageRectMm = dest,
                        SourceCropSubRect = pl.SourceCropSubRect,
                        Rotated90 = anchoredRot90,
                        ScaleFactor = 1.0,
                        ScalePercent = newScalePct,
                        FitBaseWidthMm = fitBaseW,
                        FitBaseHeightMm = fitBaseH,
                        HasManualOffset = IsCollageMoveUnlocked || session.StartHasManualOffset
                    });
                }
                else if (string.Equals(pl.Item.Id, session.ItemId, StringComparison.Ordinal))
                {
                    bool sibRot = pl.Rotated90 &&
                                  newUnrotH <= sheetRect.Width + 0.05 &&
                                  newUnrotW <= sheetRect.Height + 0.05;
                    double sibW = sibRot ? newUnrotH : newUnrotW;
                    double sibH = sibRot ? newUnrotW : newUnrotH;
                    double sibX = Math.Clamp(pl.DestRectMm.X, 0.0, Math.Max(0.0, sheetRect.Width - sibW));
                    double sibY = Math.Clamp(pl.DestRectMm.Y, 0.0, Math.Max(0.0, sheetRect.Height - sibH));
                    var sibDest = new RectMm(sibX, sibY, sibW, sibH);
                    page.Placements.Add(new CollagePlacement
                    {
                        TileKey = pl.TileKey,
                        Item = resizedItem,
                        AutoDestRectMm = pl.AutoDestRectMm,
                        DestRectMm = sibDest,
                        ImageRectMm = sibDest,
                        SourceCropSubRect = pl.SourceCropSubRect,
                        Rotated90 = sibRot,
                        ScaleFactor = 1.0,
                        ScalePercent = newScalePct,
                        FitBaseWidthMm = fitBaseW,
                        FitBaseHeightMm = fitBaseH,
                        HasManualOffset = pl.HasManualOffset
                    });
                }
                else
                {
                    page.Placements.Add(pl);
                }
            }

            liveResult.Pages.Add(page);
        }

        _collageResult = liveResult;
        OnPropertyChanged(nameof(ActiveCollagePage));
        OnPropertyChanged(nameof(PreflightImageText));
        OnPropertyChanged(nameof(PreflightDpiText));
        OnPropertyChanged(nameof(PreflightDpiLevel));
        OnPropertyChanged(nameof(IsClippedByPrinterMargin));
        OnPropertyChanged(nameof(ClipWarningText));
        SyncCollageSelectedReadout();
        RenderVersion++;
    }

    private void IncludeSelectedInCollage()
    {
        if (SelectedItem is null || SelectedItem.IsSelected) return;
        SelectedItem.IsSelected = true;
        JumpToCollagePageContaining(_selectedCollageTileKey, SelectedItem.Id);
        StatusMessage = $"Included '{SelectedItem.DisplayName}' in the collage.";
    }

    private CollagePlacement? FindCollagePlacement(string? tileKey)
    {
        if (string.IsNullOrEmpty(tileKey)) return null;
        return _collageResult.Pages
            .SelectMany(p => p.Placements)
            .FirstOrDefault(pl => string.Equals(pl.TileKey, tileKey, StringComparison.Ordinal));
    }

    private (CollagePlacement Placement, int PageIndex)? FindCollagePlacementWithPage(string? tileKey)
    {
        if (string.IsNullOrEmpty(tileKey)) return null;
        for (int i = 0; i < _collageResult.Pages.Count; i++)
        {
            var hit = _collageResult.Pages[i].Placements
                .FirstOrDefault(pl => string.Equals(pl.TileKey, tileKey, StringComparison.Ordinal));
            if (hit is not null)
            {
                return (hit, i);
            }
        }
        return null;
    }

    private CollagePlacement? FindSelectedCollagePlacement()
    {
        if (SelectedItem is null) return null;
        var exact = FindCollagePlacement(ActiveCollageTileKey);
        if (exact is not null && string.Equals(exact.Item.Id, SelectedItem.Id, StringComparison.Ordinal))
        {
            return exact;
        }
        return _collageResult.Pages
            .SelectMany(p => p.Placements)
            .FirstOrDefault(pl => string.Equals(pl.Item.Id, SelectedItem.Id, StringComparison.Ordinal));
    }

    private void JumpToCollagePageContaining(string? tileKey, string? itemId)
    {
        int pageIdx = -1;
        if (!string.IsNullOrEmpty(tileKey))
        {
            pageIdx = _collageResult.Pages.FindIndex(p =>
                p.Placements.Any(pl => string.Equals(pl.TileKey, tileKey, StringComparison.Ordinal)));
        }
        if (pageIdx < 0 && !string.IsNullOrEmpty(itemId))
        {
            pageIdx = _collageResult.Pages.FindIndex(p =>
                p.Placements.Any(pl => string.Equals(pl.Item.Id, itemId, StringComparison.Ordinal)));
        }
        if (pageIdx >= 0 && pageIdx != _collagePageIndex)
        {
            CollagePageIndex = pageIdx;
        }
    }

    private sealed record CollageResizeSession(
        string TileKey,
        string ItemId,
        CollageResizeHandle Handle,
        int StartPageIndex,
        RectMm StartDestRectMm,
        RectMm StartAutoDestRectMm,
        bool StartRotated90,
        bool StartHasManualOffset,
        CollageLayoutResult FrozenResult);

    private void ResetSelectedCollageTileOffset()
    {
        string? key = ActiveCollageTileKey;
        if (string.IsNullOrEmpty(key)) return;
        if (_settings.CollageSettings.ManualOffsets.Remove(key))
        {
            OnPropertyChanged(nameof(HasManualCollageOffsets));
            OnPropertyChanged(nameof(CollageItemOffsetXDisplay));
            OnPropertyChanged(nameof(CollageItemOffsetYDisplay));
            OnPropertyChanged(nameof(IsCollageTileOffsetModified));
            RecalculatePreview();
            RelayCommand.RaiseCanExecuteChanged();
        }
    }

    private void ApplyCollageScaleToAll()
    {
        if (SelectedItem is null) return;
        double scale = SelectedItem.Model.CollageLayout.ScalePercent;
        foreach (var q in QueueItems)
        {
            q.Model.CollageLayout.ScalePercent = scale;
            q.NotifyMetadataChanged();
        }
        StatusMessage = $"Applied collage scale ({scale:0.#}%) to all {QueueItems.Count} items.";
        RecalculatePreview();
    }

    private void FitAllCollageToOnePage()
    {
        var targets = QueueItems.Where(q => q.IsSelected).ToList();
        if (targets.Count == 0) targets = QueueItems.ToList();
        if (targets.Count == 0) return;

        double optimalScale = CollagePacker.ComputeFitAllOnOnePageScalePercent(
            targets.Select(q => q.Model).ToList(),
            _settings.CollageSettings,
            BuildPageMargin());

        foreach (var q in targets)
        {
            q.Model.CollageLayout.ScalePercent = optimalScale;
            q.NotifyMetadataChanged();
        }
        _settings.CollageSettings.ManualOffsets.Clear();
        _collagePageIndex = 0;
        OnPropertyChanged(nameof(HasManualCollageOffsets));
        StatusMessage = $"Fitted {targets.Count} item(s) onto 1 {CollageSheetDisplayName} page at {optimalScale:0.#}% scale.";
        RecalculatePreview();
        RelayCommand.RaiseCanExecuteChanged();
    }

    public void NudgeSelectedCollageTile(double dxMm, double dyMm)
    {
        if (!IsCollageMode || !IsCollageMoveUnlocked || string.IsNullOrEmpty(SelectedCollageTileKey)) return;
        var placement = FindCollagePlacement(SelectedCollageTileKey);
        if (placement is not null)
        {
            OnCollageTileMovedToPosition(SelectedCollageTileKey, placement.DestRectMm.X + dxMm, placement.DestRectMm.Y + dyMm);
        }
        else
        {
            var cur = CollageOffsetLookup(SelectedCollageTileKey);
            OnCollageTileDragged(SelectedCollageTileKey, cur.X + dxMm, cur.Y + dyMm);
        }
    }

    public void ResetCollagePositions()
    {
        _settings.CollageSettings.ManualOffsets.Clear();
        OnPropertyChanged(nameof(HasManualCollageOffsets));
        OnPropertyChanged(nameof(CollageItemOffsetXDisplay));
        OnPropertyChanged(nameof(CollageItemOffsetYDisplay));
        OnPropertyChanged(nameof(IsCollageTileOffsetModified));
        RecalculatePreview();
        RelayCommand.RaiseCanExecuteChanged();
        StatusMessage = $"Reset all {CollageSheetDisplayName} collage positions back to Auto-Fit.";
    }

    private void ApplyCollageSheetPreset(PaperSizeSpec spec)
    {
        _settings.CollageSettings.SheetPresetId = spec.Id;
        _settings.CollageSettings.SheetName = spec.Name;
        _settings.CollageSettings.SheetWidthMm = spec.WidthMm;
        _settings.CollageSettings.SheetHeightMm = spec.HeightMm;
        _settings.CollageSettings.ManualOffsets.Clear();
        _collagePageIndex = 0;
        SaveSettings();
        NotifyCollageSheetChanged();
        RecalculatePreview();
        RelayCommand.RaiseCanExecuteChanged();
        StatusMessage = $"Collage sheet set to '{spec.Name}' ({CollageSheetActiveSummary}).";
    }

    private void SwapCollageSheetOrientation()
    {
        double w = _settings.CollageSettings.SheetWidthMm;
        double h = _settings.CollageSettings.SheetHeightMm;
        if (Math.Abs(w - h) < 0.05) return;

        _settings.CollageSettings.SheetWidthMm = h;
        _settings.CollageSettings.SheetHeightMm = w;
        _settings.CollageSettings.ManualOffsets.Clear();
        _collagePageIndex = 0;
        SaveSettings();
        NotifyCollageSheetChanged();
        RecalculatePreview();
        RelayCommand.RaiseCanExecuteChanged();
        StatusMessage = $"Swapped collage sheet to {CollageSheetDisplayName} ({CollageSheetActiveSummary}).";
    }

    private void NotifyCollageSheetChanged()
    {
        OnPropertyChanged(nameof(CollageSheetDisplayName));
        OnPropertyChanged(nameof(CollageSheetOrientationLabel));
        OnPropertyChanged(nameof(CollageSheetDimensionsText));
        OnPropertyChanged(nameof(CollageSheetActiveSummary));
        OnPropertyChanged(nameof(IsSelectedCollageSheetCustom));
        OnPropertyChanged(nameof(PrintButtonLabel));
        OnPropertyChanged(nameof(CollageSummaryText));
        OnPropertyChanged(nameof(CollageLockTooltip));
        OnPropertyChanged(nameof(EditingFromCollageBannerText));
        OnPropertyChanged(nameof(PreviewDimensionBadge));
        OnPropertyChanged(nameof(PreflightPaperText));
        OnPropertyChanged(nameof(ClipWarningText));
        OnPropertyChanged(nameof(HasManualCollageOffsets));
    }

    public void EnterSingleImageEdit(PrintPageItem? item)
    {
        if (item is null) return;
        var vm = QueueItems.FirstOrDefault(q => q.Id == item.Id);
        if (vm is not null)
        {
            EnterSingleImageEdit(vm);
        }
    }

    public void EnterSingleImageEdit(QueueItemViewModel? vm)
    {
        if (vm is null) return;
        bool cameFromCollage = WorkflowMode == PrintWorkflowMode.A4Collage || _isEditingItemFromCollage;
        SelectedItem = vm;
        WorkflowMode = PrintWorkflowMode.Individual;
        IsEditingItemFromCollage = cameFromCollage;
        SelectedInspectorTab = 1; // Focus Image tab directly
        StatusMessage = cameFromCollage
            ? $"Editing '{vm.DisplayName}'. Click 'Back to Collage' (or press Esc) when done."
            : $"Editing '{vm.DisplayName}'.";
    }

    public void ReturnToCollage()
    {
        if (_editDebounceTimer.IsEnabled)
        {
            RefreshActivePreviewBitmap();
        }
        if (IsCropMode) IsCropMode = false;
        IsEditingItemFromCollage = false;
        WorkflowMode = PrintWorkflowMode.A4Collage;
        SelectedInspectorTab = 0; // Focus Collage Sheet tab
        StatusMessage = $"Returned to {CollageSheetDisplayName} collage sheet.";
    }

    private void SetAllSelected(bool selected)
    {
        foreach (var q in QueueItems) q.IsSelected = selected;
        RecalculatePreview();
    }

    private void ApplyLayoutToAll()
    {
        if (SelectedItem is null) return;
        var src = SelectedItem.Model;
        var pageMargin = BuildPageMargin();
        foreach (var q in QueueItems)
        {
            if (q == SelectedItem) continue;
            q.Model.PaperSize = src.PaperSize.Clone();
            q.Model.UserMargin = pageMargin.Clone();
            q.Model.Layout = src.Layout.Clone();
            q.NotifyMetadataChanged();
        }
        StatusMessage = $"Applied paper size & layout from '{src.DisplayName}' to all {QueueItems.Count} items.";
        RecalculatePreview();
    }

    public void OnOffsetDragged(double xMm, double yMm)
    {
        _offsetXMm = xMm;
        _offsetYMm = yMm;
        if (SelectedItem is not null)
        {
            SelectedItem.Model.Layout.OffsetXMm = xMm;
            SelectedItem.Model.Layout.OffsetYMm = yMm;
        }
        OnPropertyChanged(nameof(OffsetXMm));
        OnPropertyChanged(nameof(OffsetYMm));
        OnPropertyChanged(nameof(IsOffsetModified));
        RecalculatePreview();
    }

    public void OnCropChanged(CropRect crop)
    {
        if (SelectedItem is null) return;
        SelectedItem.Model.Edits.Crop = crop.Clamp();
        RenderVersion++;
    }

    private void ToggleCropMode()
    {
        if (SelectedItem is null) return;
        IsCropMode = !IsCropMode;
    }

    private void RotateSelected(int degrees)
    {
        if (SelectedItem is null) return;
        SelectedItem.Model.Edits.RotateBy(degrees);
        RefreshActivePreviewBitmap();
        RecalculatePreview();
    }

    private void FlipHorizontalSelected()
    {
        if (SelectedItem is null) return;
        SelectedItem.Model.Edits.ToggleFlipHorizontal();
        RefreshActivePreviewBitmap();
    }

    private void FlipVerticalSelected()
    {
        if (SelectedItem is null) return;
        SelectedItem.Model.Edits.ToggleFlipVertical();
        RefreshActivePreviewBitmap();
    }

    private void ResetPosition()
    {
        if (SelectedItem is null) return;
        SelectedItem.Model.Layout.OffsetXMm = 0;
        SelectedItem.Model.Layout.OffsetYMm = 0;
        _offsetXMm = 0;
        _offsetYMm = 0;
        OnPropertyChanged(nameof(OffsetXMm));
        OnPropertyChanged(nameof(OffsetYMm));
        OnPropertyChanged(nameof(IsOffsetModified));
        RecalculatePreview();
    }

    private void SwapPaperDimensions()
    {
        var spec = GetCurrentPaperSpecMm();
        double tmp = spec.WidthMm;
        spec.WidthMm = spec.HeightMm;
        spec.HeightMm = tmp;

        _suppressUpdates = true;
        _paperWidthDisplay = UnitConverter.RoundForUnit(spec.WidthMm, Unit);
        _paperHeightDisplay = UnitConverter.RoundForUnit(spec.HeightMm, Unit);
        _suppressUpdates = false;
        OnPropertyChanged(nameof(PaperWidthDisplay));
        OnPropertyChanged(nameof(PaperHeightDisplay));
        OnManualPaperDimensionChanged();
        StatusMessage = $"Swapped paper size to {UnitConverter.Format(spec.WidthMm, Unit)} × {UnitConverter.Format(spec.HeightMm, Unit)}.";
    }

    private void ApplyQuickMargin(object? parameter)
    {
        if (parameter is not string s) return;
        if (string.Equals(s, "printer", StringComparison.OrdinalIgnoreCase))
        {
            AutoReadPrinterMargin();
            return;
        }
        if (double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double mm))
        {
            var m = MarginSpec.Uniform(Math.Clamp(mm, 0, 100));
            ApplyPageMarginToUi(m);
            PersistPageMarginAndRecalc();
            StatusMessage = $"Set uniform page margin to {UnitConverter.Format(mm, Unit)}.";
        }
    }

    private void FitToPrintable()
    {
        if (SelectedItem is null) return;
        _offsetXMm = 0;
        _offsetYMm = 0;
        SelectedItem.Model.Layout.OffsetXMm = 0;
        SelectedItem.Model.Layout.OffsetYMm = 0;
        OnPropertyChanged(nameof(OffsetXMm));
        OnPropertyChanged(nameof(OffsetYMm));
        OnPropertyChanged(nameof(IsOffsetModified));
        ScalingMode = ImageScalingMode.FitToPrintable;
        StatusMessage = "Fitted image inside printable area and centered offsets.";
    }

    private void NotifyQueueStateChanged()
    {
        OnPropertyChanged(nameof(HasQueueItems));
        OnPropertyChanged(nameof(IsQueueEmpty));
        OnPropertyChanged(nameof(QueueHeaderSummary));
        OnPropertyChanged(nameof(ShowEmptyCanvasPrompt));
        OnPropertyChanged(nameof(ShowEmptyCollagePrompt));
        RelayCommand.RaiseCanExecuteChanged();
    }

    private void ResetCrop()
    {
        if (SelectedItem is null) return;
        SelectedItem.Model.Edits.Crop = CropRect.Full();
        RefreshActivePreviewBitmap();
        RecalculatePreview();
    }

    private void ResetAdjustments()
    {
        if (SelectedItem is null) return;
        SelectedItem.Model.Edits.ResetAdjustments();
        _suppressUpdates = true;
        _brightness = 0;
        _contrast = 0;
        _itemColorMode = ColorRenderMode.Auto;
        _suppressUpdates = false;
        OnPropertyChanged(nameof(Brightness));
        OnPropertyChanged(nameof(Contrast));
        OnPropertyChanged(nameof(ItemColorMode));
        OnPropertyChanged(nameof(IsBrightnessModified));
        OnPropertyChanged(nameof(IsContrastModified));
        RefreshActivePreviewBitmap();
    }

    private void RefreshPrinters()
    {
        var prev = SelectedPrinter ?? _settings.LastPrinterName;
        InstalledPrinters.Clear();
        foreach (var name in PrinterDiscoveryService.GetInstalledPrinterNames())
        {
            InstalledPrinters.Add(name);
        }

        string? next = !string.IsNullOrWhiteSpace(prev) && InstalledPrinters.Contains(prev)
            ? prev
            : PrinterDiscoveryService.GetDefaultPrinterName();

        if (next is null || !InstalledPrinters.Contains(next))
        {
            next = InstalledPrinters.FirstOrDefault();
        }

        _selectedPrinter = next;
        _settings.LastPrinterName = next;
        OnPropertyChanged(nameof(SelectedPrinter));
        OnPropertyChanged(nameof(ActivePrinterShortName));
        LoadSelectedPrinterCapabilities();
        SaveSettings();
        RelayCommand.RaiseCanExecuteChanged();
    }

    private void LoadSelectedPrinterCapabilities()
    {
        PaperSources.Clear();
        PrinterResolutions.Clear();
        FormStatusMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(SelectedPrinter)) return;

        _activeCapabilities = PrinterDiscoveryService.QueryCapabilities(SelectedPrinter);
        foreach (var s in _activeCapabilities.PaperSources) PaperSources.Add(s);
        foreach (var r in _activeCapabilities.Resolutions) PrinterResolutions.Add(r);

        if (_settings.LastPaperSourcePerPrinter.TryGetValue(SelectedPrinter, out var lastSrc) &&
            PaperSources.Any(s => string.Equals(s.Name, lastSrc, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedPaperSource = lastSrc;
        }
        else
        {
            SelectedPaperSource = PaperSources.FirstOrDefault()?.Name;
        }

        SelectedResolution = PrinterResolutions.FirstOrDefault()?.DisplayName;

        // Update detected printer hardware printable area for warnings and dead-zone guides
        _detectedPrinterMargin = _activeCapabilities.DetectedHardMargin.Clone();
        _detectedPrinterMarginWasFallback = _activeCapabilities.HardMarginWasFallback;

        if (!_hasInitializedPageMargin)
        {
            _hasInitializedPageMargin = true;
            MarginSpec initialMargin;
            if (_settings.PageMargin is not null)
            {
                initialMargin = _settings.PageMargin.Clone();
            }
            else if (_settings.PrinterUnprintableMargins.TryGetValue(SelectedPrinter, out var legacySaved))
            {
                initialMargin = legacySaved.Clone();
                _settings.PageMargin = initialMargin.Clone();
            }
            else
            {
                initialMargin = _detectedPrinterMargin.Clone();
            }
            ApplyPageMarginToUi(initialMargin);
        }

        NotifyPrinterMarginProperties();
        UpdateSuggestions();
        RecalculatePreview();
    }

    private void AutoReadPrinterMargin()
    {
        if (string.IsNullOrWhiteSpace(SelectedPrinter)) return;
        var (margin, wasFallback) = PrinterDiscoveryService.DetectHardMarginsMm(SelectedPrinter);
        _detectedPrinterMargin = margin.Clone();
        _detectedPrinterMarginWasFallback = wasFallback;
        ApplyPageMarginToUi(margin);
        _settings.PageMargin = BuildPageMargin();
        SaveSettings();
        NotifyPrinterMarginProperties();
        StatusMessage = wasFallback
            ? $"Driver reported zero hard margin; set margin to default {FormatMarginForUnit(margin, Unit)}."
            : $"Matched margin to printer printable area: {FormatMarginForUnit(margin, Unit)}.";
        RecalculatePreview();
    }

    private void OpenDriverProperties()
    {
        if (string.IsNullOrWhiteSpace(SelectedPrinter)) return;
        var hwnd = Application.Current.MainWindow is not null
            ? new WindowInteropHelper(Application.Current.MainWindow).Handle
            : IntPtr.Zero;
        _driverDevModes.TryGetValue(SelectedPrinter, out var existing);
        var updated = PrinterDiscoveryService.ShowDriverPropertiesDialog(hwnd, SelectedPrinter, existing);
        if (updated is not null)
        {
            _driverDevModes[SelectedPrinter] = updated;
            StatusMessage = $"Saved driver properties for '{SelectedPrinter}' for this session.";
        }
        LoadSelectedPrinterCapabilities();
    }

    private void RegisterWindowsForm()
    {
        if (string.IsNullOrWhiteSpace(SelectedPrinter)) return;
        double widthMm;
        double heightMm;
        if (IsCollageMode)
        {
            widthMm = _settings.CollageSettings.SheetWidthMm;
            heightMm = _settings.CollageSettings.SheetHeightMm;
        }
        else
        {
            var spec = GetCurrentPaperSpecMm();
            widthMm = spec.WidthMm;
            heightMm = spec.HeightMm;
        }

        string defaultName = WindowsFormManager.BuildDefaultFormName(widthMm, heightMm);
        var owner = Application.Current.MainWindow;
        string? formName = owner is not null
            ? PromptDialog.Show(owner, "Register Windows Form", "Form name (requires Administrator approval via UAC):", defaultName)
            : defaultName;

        if (string.IsNullOrWhiteSpace(formName)) return;

        var res = WindowsFormManager.RegisterFormElevated(SelectedPrinter, formName, widthMm, heightMm);
        FormStatusMessage = res.Message;
        StatusMessage = res.Message;

        if (res.Success)
        {
            LoadSelectedPrinterCapabilities();
        }
    }

    private void ReloadPresets()
    {
        string? prevId = _selectedPreset?.Id;
        AllPresets.Clear();
        FavoritePresets.Clear();
        foreach (var p in PresetSuggestionService.GetAllPresets(_settings))
        {
            AllPresets.Add(p);
            if (p.IsFavorite) FavoritePresets.Add(p);
        }

        CollageSheetPresets.Clear();
        foreach (var p in PresetSuggestionService.GetCollageSheetPresets(_settings))
        {
            CollageSheetPresets.Add(p);
        }

        var resolvedCollage = PresetSuggestionService.ResolveCollageSheetPreset(_settings.CollageSettings, CollageSheetPresets);
        bool collageSettingsChanged = false;
        bool collageDimensionsChanged = false;

        if (!string.Equals(_settings.CollageSettings.SheetPresetId, resolvedCollage.Id, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_settings.CollageSettings.SheetName, resolvedCollage.Name, StringComparison.Ordinal))
        {
            _settings.CollageSettings.SheetPresetId = resolvedCollage.Id;
            _settings.CollageSettings.SheetName = resolvedCollage.Name;
            collageSettingsChanged = true;
        }

        if (!resolvedCollage.Matches(_settings.CollageSettings.SheetWidthMm, _settings.CollageSettings.SheetHeightMm, toleranceMm: 0.5, ignoreOrientation: true))
        {
            _settings.CollageSettings.SheetWidthMm = resolvedCollage.WidthMm;
            _settings.CollageSettings.SheetHeightMm = resolvedCollage.HeightMm;
            _settings.CollageSettings.ManualOffsets.Clear();
            _collagePageIndex = 0;
            collageSettingsChanged = true;
            collageDimensionsChanged = true;
        }

        if (collageSettingsChanged)
        {
            SaveSettings();
        }

        _suppressUpdates = true;
        _selectedPreset = AllPresets.FirstOrDefault(p => p.Id == prevId) ?? AllPresets.FirstOrDefault();
        _selectedCollageSheetPreset = CollageSheetPresets.FirstOrDefault(p =>
            string.Equals(p.Id, resolvedCollage.Id, StringComparison.OrdinalIgnoreCase)) ?? CollageSheetPresets.FirstOrDefault();
        _suppressUpdates = false;

        OnPropertyChanged(nameof(SelectedPreset));
        OnPropertyChanged(nameof(IsSelectedPresetFavorite));
        OnPropertyChanged(nameof(FavoriteToggleTooltip));
        OnPropertyChanged(nameof(SelectedCollageSheetPreset));
        NotifyCollageSheetChanged();

        if (collageDimensionsChanged && IsCollageMode)
        {
            RecalculatePreview();
        }
    }

    private void ApplyPreset(PaperSizeSpec spec)
    {
        _suppressUpdates = true;
        _isTemporarySize = spec.IsTemporary;
        SyncPaperInputsFromSpec(spec);
        var matching = AllPresets.FirstOrDefault(p => p.Id == spec.Id);
        if (matching is not null) _selectedPreset = matching;
        _suppressUpdates = false;

        OnPropertyChanged(nameof(SelectedPreset));
        OnPropertyChanged(nameof(IsSelectedPresetFavorite));
        OnPropertyChanged(nameof(FavoriteToggleTooltip));
        OnPropertyChanged(nameof(IsTemporarySize));

        if (SelectedItem is not null)
        {
            SelectedItem.Model.PaperSize = spec.Clone();
            SelectedItem.NotifyMetadataChanged();
        }
        else
        {
            _settings.DefaultPaperSize = spec.Clone();
            SaveSettings();
        }

        UpdateSuggestions();
        RecalculatePreview();
    }

    private void ToggleFavoritePreset()
    {
        if (SelectedPreset is null) return;
        string id = SelectedPreset.Id;
        if (_settings.FavoritePresetIds.Contains(id, StringComparer.OrdinalIgnoreCase))
        {
            _settings.FavoritePresetIds.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            _settings.FavoritePresetIds.Add(id);
        }
        SaveSettings();
        ReloadPresets();
    }

    private void SaveCustomPreset()
    {
        var spec = GetCurrentPaperSpecMm();
        var owner = Application.Current.MainWindow;
        string defaultName = $"Custom {spec.WidthMm:0.#}×{spec.HeightMm:0.#}";
        string? name = owner is not null
            ? PromptDialog.Show(owner, "Save Paper Preset", "Preset name:", defaultName)
            : defaultName;

        if (string.IsNullOrWhiteSpace(name)) return;

        var newPreset = new PaperSizeSpec
        {
            Id = "custom-" + Guid.NewGuid().ToString("N")[..8],
            Name = name,
            WidthMm = Math.Round(spec.WidthMm, 1),
            HeightMm = Math.Round(spec.HeightMm, 1),
            IsBuiltIn = false,
            IsTemporary = false
        };

        _settings.CustomPresets.Add(newPreset);
        SaveSettings();
        ReloadPresets();
        ApplyPreset(newPreset);
        StatusMessage = $"Saved custom preset '{name}' ({newPreset.DisplayDimensions}).";
    }

    private void DeleteCustomPreset()
    {
        if (SelectedPreset is null || SelectedPreset.IsBuiltIn) return;
        string id = SelectedPreset.Id;
        string name = SelectedPreset.Name;
        _settings.CustomPresets.RemoveAll(p => p.Id == id);
        _settings.FavoritePresetIds.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        SaveSettings();
        ReloadPresets();
        StatusMessage = $"Deleted preset '{name}'.";
    }

    private void ToggleTheme() => IsDarkTheme = !IsDarkTheme;

    private bool CanExecutePrint() =>
        !IsPrinting &&
        !string.IsNullOrWhiteSpace(SelectedPrinter) &&
        (QueueItems.Count > 0);

    private async void ExecutePrint()
    {
        if (IsPrinting || string.IsNullOrWhiteSpace(SelectedPrinter)) return;

        var targets = ResolvePrintTargets().Select(t => t.CloneSettingsOnly()).ToList();
        if (targets.Count == 0)
        {
            StatusMessage = "No images match the selected print scope.";
            return;
        }

        var activePageMargin = BuildPageMargin();
        foreach (var target in targets)
        {
            target.UserMargin = activePageMargin.Clone();
        }

        _driverDevModes.TryGetValue(SelectedPrinter, out var driverDevMode);
        var options = new PrintJobOptions
        {
            PrinterName = SelectedPrinter,
            WorkflowMode = WorkflowMode,
            Scope = PrintScope,
            PaperSourceName = SelectedPaperSource,
            ResolutionName = SelectedResolution,
            GlobalCopies = GlobalCopies,
            GlobalColorOverride = GlobalColorMode == ColorRenderMode.Auto ? null : GlobalColorMode,
            PrinterUnprintableMargin = _detectedPrinterMargin.Clone(),
            PageMargin = activePageMargin,
            EnableA4CompatibilityFallback = EnableA4CompatibilityFallback,
            CompatibilityTrayAlignment = CompatibilityTrayAlignment,
            CollageSettings = _settings.CollageSettings.Clone(),
            BaseDriverDevMode = driverDevMode
        };

        IsPrinting = true;
        StatusMessage = $"Sending {targets.Count} item(s) to '{options.PrinterName}'...";
        try
        {
            var log = await Task.Run(() => _printEngine.Print(targets, options));
            DiagnosticsLogText = log.FormatFull();
            StatusMessage = log.Succeeded
                ? $"Print job sent ({log.TotalPagesPrinted} page(s)) — {log.AppliedStrategy}"
                : $"Print failed: {log.ErrorMessage}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Print error: {ex.Message}";
        }
        finally
        {
            IsPrinting = false;
        }
    }

    private List<PrintPageItem> ResolvePrintTargets()
    {
        if (WorkflowMode == PrintWorkflowMode.A4Collage)
        {
            var checkedItems = QueueItems.Where(q => q.IsSelected).Select(q => q.Model).ToList();
            return checkedItems.Count > 0 ? checkedItems : QueueItems.Select(q => q.Model).ToList();
        }

        return PrintScope switch
        {
            PrintScopeMode.SelectedItems => QueueItems.Where(q => q.IsSelected).Select(q => q.Model).ToList(),
            PrintScopeMode.AllItems => QueueItems.Select(q => q.Model).ToList(),
            _ => SelectedItem is not null ? new List<PrintPageItem> { SelectedItem.Model } : new List<PrintPageItem>()
        };
    }

    #endregion

    #region Internal Sync Helpers

    private void OnQueueItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QueueItemViewModel.IsSelected) ||
            e.PropertyName == nameof(QueueItemViewModel.Copies))
        {
            OnPropertyChanged(nameof(QueueHeaderSummary));
            if (WorkflowMode == PrintWorkflowMode.A4Collage)
            {
                RecalculatePreview();
            }
        }
    }

    private void OnManualPaperDimensionChanged()
    {
        var spec = GetCurrentPaperSpecMm();
        spec.IsTemporary = true;
        spec.Name = "Temporary";
        _isTemporarySize = true;
        OnPropertyChanged(nameof(IsTemporarySize));

        // If the user explicitly typed inverted W/H while in a fixed Portrait/Landscape mode,
        // align OrientationMode with their typed dimensions so preview matches what they typed.
        if (spec.WidthMm > spec.HeightMm + 0.5 && _orientationMode == PaperOrientationMode.Portrait)
        {
            _orientationMode = PaperOrientationMode.Landscape;
            if (SelectedItem is not null) SelectedItem.Model.Layout.OrientationMode = _orientationMode;
            OnPropertyChanged(nameof(OrientationMode));
        }
        else if (spec.HeightMm > spec.WidthMm + 0.5 && _orientationMode == PaperOrientationMode.Landscape)
        {
            _orientationMode = PaperOrientationMode.Portrait;
            if (SelectedItem is not null) SelectedItem.Model.Layout.OrientationMode = _orientationMode;
            OnPropertyChanged(nameof(OrientationMode));
        }

        if (SelectedItem is not null)
        {
            SelectedItem.Model.PaperSize = spec.Clone();
            SelectedItem.NotifyMetadataChanged();
        }
        else
        {
            _settings.DefaultPaperSize = spec.Clone();
            SaveSettings();
        }

        UpdateSuggestions();
        RecalculatePreview();
    }

    private void UpdateSuggestions()
    {
        var spec = GetCurrentPaperSpecMm();
        NearestSuggestion = PresetSuggestionService.FindNearestPreset(spec.WidthMm, spec.HeightMm, AllPresets);
        NearestPrinterForm = _activeCapabilities is not null
            ? PresetSuggestionService.FindNearestPrinterForm(spec.WidthMm, spec.HeightMm, _activeCapabilities.PaperSizes)
            : null;
    }

    private void SyncPaperInputsFromSpec(PaperSizeSpec spec)
    {
        _paperWidthDisplay = UnitConverter.RoundForUnit(spec.WidthMm, Unit);
        _paperHeightDisplay = UnitConverter.RoundForUnit(spec.HeightMm, Unit);
        OnPropertyChanged(nameof(PaperWidthDisplay));
        OnPropertyChanged(nameof(PaperHeightDisplay));
    }

    private PaperSizeSpec GetCurrentPaperSpecMm() => new()
    {
        Id = _isTemporarySize || _selectedPreset is null ? "temp-" + Guid.NewGuid().ToString("N")[..6] : _selectedPreset.Id,
        Name = _isTemporarySize || _selectedPreset is null ? "Temporary" : _selectedPreset.Name,
        WidthMm = Math.Max(5.0, Math.Round(UnitConverter.ToMm(_paperWidthDisplay, Unit), 1)),
        HeightMm = Math.Max(5.0, Math.Round(UnitConverter.ToMm(_paperHeightDisplay, Unit), 1)),
        IsTemporary = _isTemporarySize
    };

    private MarginSpec BuildPageMargin() => new()
    {
        TopMm = _marginTopMm,
        RightMm = _marginRightMm,
        BottomMm = _marginBottomMm,
        LeftMm = _marginLeftMm,
        IsUniform = _marginUniform
    };

    private void ApplyPageMarginToUi(MarginSpec m)
    {
        _marginUniform = m.IsUniform;
        _marginTopMm = m.TopMm;
        _marginRightMm = m.RightMm;
        _marginBottomMm = m.BottomMm;
        _marginLeftMm = m.LeftMm;
        OnPropertyChanged(nameof(MarginUniform));
        OnPropertyChanged(nameof(MarginTop));
        OnPropertyChanged(nameof(MarginRight));
        OnPropertyChanged(nameof(MarginBottom));
        OnPropertyChanged(nameof(MarginLeft));
        NotifyPrinterMarginProperties();
    }

    private void PersistPageMarginAndRecalc()
    {
        var margin = BuildPageMargin();
        _hasInitializedPageMargin = true;
        _settings.PageMargin = margin.Clone();
        foreach (var q in QueueItems)
        {
            q.Model.UserMargin = margin.Clone();
        }
        SaveSettings();
        NotifyPrinterMarginProperties();
        RecalculatePreview();
    }

    private void NotifyPrinterMarginProperties()
    {
        OnPropertyChanged(nameof(DetectedPrinterMarginText));
        OnPropertyChanged(nameof(IsMarginBelowPrinterPrintableArea));
        OnPropertyChanged(nameof(MarginBelowPrinterWarningText));
    }

    private static string FormatMarginForUnit(MarginSpec m, MeasurementUnit unit)
    {
        bool allEqual =
            Math.Abs(m.TopMm - m.RightMm) < 0.05 &&
            Math.Abs(m.TopMm - m.BottomMm) < 0.05 &&
            Math.Abs(m.TopMm - m.LeftMm) < 0.05;

        if (allEqual)
        {
            return UnitConverter.Format(m.TopMm, unit);
        }

        string suffix = UnitConverter.UnitSuffix(unit);
        return $"T:{UnitConverter.Format(m.TopMm, unit, false)} " +
               $"R:{UnitConverter.Format(m.RightMm, unit, false)} " +
               $"B:{UnitConverter.Format(m.BottomMm, unit, false)} " +
               $"L:{UnitConverter.Format(m.LeftMm, unit, false)} {suffix}";
    }

    private void NotifyUnitDependentProperties()
    {
        OnPropertyChanged(nameof(MarginTop));
        OnPropertyChanged(nameof(MarginRight));
        OnPropertyChanged(nameof(MarginBottom));
        OnPropertyChanged(nameof(MarginLeft));
        NotifyPrinterMarginProperties();
        OnPropertyChanged(nameof(CustomWidthMm));
        OnPropertyChanged(nameof(CustomHeightMm));
        OnPropertyChanged(nameof(OffsetXMm));
        OnPropertyChanged(nameof(OffsetYMm));
        OnPropertyChanged(nameof(CollageGapMm));
        OnPropertyChanged(nameof(CollageItemWidthDisplay));
        OnPropertyChanged(nameof(CollageItemHeightDisplay));
        OnPropertyChanged(nameof(CollageItemOffsetXDisplay));
        OnPropertyChanged(nameof(CollageItemOffsetYDisplay));
        OnPropertyChanged(nameof(CollageSheetDimensionsText));
        OnPropertyChanged(nameof(CollageSheetActiveSummary));
        OnPropertyChanged(nameof(PreviewDimensionBadge));
        OnPropertyChanged(nameof(PreflightPaperText));
        OnPropertyChanged(nameof(PreflightImageText));
        OnPropertyChanged(nameof(PreflightDpiText));
        OnPropertyChanged(nameof(PreflightDpiLevel));
    }

    private void SyncInspectorFromSelectedItem()
    {
        if (SelectedItem is null) return;
        _suppressUpdates = true;
        var m = SelectedItem.Model;

        SyncPaperInputsFromSpec(m.PaperSize);
        _isTemporarySize = m.PaperSize.IsTemporary;
        _selectedPreset = m.PaperSize.IsTemporary ? null : AllPresets.FirstOrDefault(p => p.Id == m.PaperSize.Id);

        _orientationMode = m.Layout.OrientationMode;
        _scalingMode = m.Layout.ScalingMode;
        _scalePercent = m.Layout.ScalePercent;
        _customWidthMm = m.Layout.CustomWidthMm ?? 0;
        _customHeightMm = m.Layout.CustomHeightMm ?? 0;
        _lockAspectRatio = m.Layout.LockAspectRatio;
        _alignment = m.Layout.Alignment;
        _offsetXMm = m.Layout.OffsetXMm;
        _offsetYMm = m.Layout.OffsetYMm;
        _itemCopies = m.Copies;

        _brightness = m.Edits.Brightness;
        _contrast = m.Edits.Contrast;
        _itemColorMode = m.Edits.ColorMode;

        _collageItemScalePercent = Math.Clamp(m.CollageLayout.ScalePercent, CollageItemLayout.MinScalePercent, CollageItemLayout.MaxScalePercent);
        var (cBaseW, cBaseH) = CollagePacker.GetContainerFitBase(m, _settings.CollageSettings, BuildPageMargin());
        _collageItemWidthMm = Math.Round(cBaseW * (_collageItemScalePercent / 100.0), 2);
        _collageItemHeightMm = Math.Round(cBaseH * (_collageItemScalePercent / 100.0), 2);

        _suppressUpdates = false;

        OnPropertyChanged(string.Empty); // Sync all inspector bindings cleanly
        UpdateSuggestions();
    }

    private void SyncCollageSelectedReadout()
    {
        if (SelectedItem is null)
        {
            _suppressUpdates = true;
            _collageItemScalePercent = CollageItemLayout.DefaultScalePercent;
            _collageItemWidthMm = 0;
            _collageItemHeightMm = 0;
            _suppressUpdates = false;
        }
        else
        {
            var m = SelectedItem.Model;
            double scalePct = Math.Clamp(m.CollageLayout.ScalePercent, CollageItemLayout.MinScalePercent, CollageItemLayout.MaxScalePercent);
            var (baseW, baseH) = CollagePacker.GetContainerFitBase(m, _settings.CollageSettings, BuildPageMargin());
            _suppressUpdates = true;
            _collageItemScalePercent = Math.Round(scalePct, 1);
            _collageItemWidthMm = Math.Round(baseW * (scalePct / 100.0), 2);
            _collageItemHeightMm = Math.Round(baseH * (scalePct / 100.0), 2);
            _suppressUpdates = false;
        }

        OnPropertyChanged(nameof(SelectedCollageItemName));
        OnPropertyChanged(nameof(CollageItemScalePercent));
        OnPropertyChanged(nameof(IsCollageScaleModified));
        OnPropertyChanged(nameof(CollageItemWidthDisplay));
        OnPropertyChanged(nameof(CollageItemHeightDisplay));
        OnPropertyChanged(nameof(CollageItemOffsetXDisplay));
        OnPropertyChanged(nameof(CollageItemOffsetYDisplay));
        OnPropertyChanged(nameof(IsCollageTileOffsetModified));
    }

    private void SyncCustomSizeReadout()
    {
        if (_activeLayout is null) return;
        _suppressUpdates = true;
        _customWidthMm = Math.Round(_activeLayout.ImageDrawRectMm.Width, 2);
        _customHeightMm = Math.Round(_activeLayout.ImageDrawRectMm.Height, 2);
        _scalePercent = Math.Clamp(Math.Round(_activeLayout.EffectiveScalePercent, 1), 10, 400);
        _suppressUpdates = false;
        OnPropertyChanged(nameof(CustomWidthMm));
        OnPropertyChanged(nameof(CustomHeightMm));
        OnPropertyChanged(nameof(ScalePercent));
        OnPropertyChanged(nameof(IsScaleModified));
    }

    private void SchedulePreviewBitmapRefresh()
    {
        _editDebounceTimer.Stop();
        _editDebounceTimer.Start();
    }

    private void RefreshActivePreviewBitmap()
    {
        _editDebounceTimer.Stop();
        if (SelectedItem is null)
        {
            ActiveImage = null;
            return;
        }

        SelectedItem.InvalidatePreviewCache();
        ColorRenderMode? ov = GlobalColorMode == ColorRenderMode.Auto ? null : GlobalColorMode;
        if (IsCropMode)
        {
            ActiveImage = SelectedItem.GetUncroppedPreviewImage(ov);
        }
        else
        {
            SelectedItem.RefreshPreview(ov);
            ActiveImage = SelectedItem.GetPreviewImage(ov);
        }
        RenderVersion++;
    }

    private void RecalculatePreview()
    {
        var pageMargin = BuildPageMargin();
        var hardwareMargin = _detectedPrinterMargin.Clone();

        if (WorkflowMode == PrintWorkflowMode.A4Collage)
        {
            var selected = QueueItems.Where(q => q.IsSelected).Select(q => q.Model).ToList();
            if (selected.Count == 0 && QueueItems.Count > 0)
            {
                selected = QueueItems.Select(q => q.Model).ToList();
            }

            _collageResult = CollagePacker.Pack(selected, _settings.CollageSettings, pageMargin, hardwareMargin);
            if (_collagePageIndex >= _collageResult.Pages.Count)
            {
                _collagePageIndex = Math.Max(0, _collageResult.Pages.Count - 1);
            }
            if (SelectedItem is not null &&
                !string.IsNullOrEmpty(_selectedCollageTileKey) &&
                _selectedCollageTileKey.StartsWith($"{SelectedItem.Id}#", StringComparison.Ordinal) &&
                FindCollagePlacement(_selectedCollageTileKey) is null)
            {
                var fallbackTile = _collageResult.Pages
                    .SelectMany(p => p.Placements)
                    .FirstOrDefault(pl => string.Equals(pl.Item.Id, SelectedItem.Id, StringComparison.Ordinal));
                if (fallbackTile is not null)
                {
                    _selectedCollageTileKey = fallbackTile.TileKey;
                    OnPropertyChanged(nameof(SelectedCollageTileKey));
                }
            }
            OnPropertyChanged(nameof(ActiveCollagePage));
            OnPropertyChanged(nameof(CollagePageCount));
            OnPropertyChanged(nameof(CollagePageIndex));
            OnPropertyChanged(nameof(CollageSummaryText));
            OnPropertyChanged(nameof(CollagePageLabel));
            OnPropertyChanged(nameof(PreviewDimensionBadge));
            OnPropertyChanged(nameof(PreflightPaperText));
            OnPropertyChanged(nameof(PreflightImageText));
            OnPropertyChanged(nameof(PreflightDpiText));
            OnPropertyChanged(nameof(PreflightDpiLevel));
            OnPropertyChanged(nameof(ShowEmptyCollagePrompt));
            OnPropertyChanged(nameof(IsSelectedItemExcludedFromCollage));
            OnPropertyChanged(nameof(PrintButtonLabel));
            OnPropertyChanged(nameof(IsClippedByPrinterMargin));
            OnPropertyChanged(nameof(ClipWarningText));
            SyncCollageSelectedReadout();
            RenderVersion++;
            RelayCommand.RaiseCanExecuteChanged();
            return;
        }

        if (SelectedItem is not null)
        {
            SelectedItem.Model.UserMargin = pageMargin.Clone();
            ActiveLayout = LayoutCalculator.Calculate(SelectedItem.Model, hardwareMargin, pageMargin);
            // Always synchronize displayed image width, height & effective scale % so inspector
            // readouts never show 0×0 or stale dimensions after rotation, crop, or Scale% drag.
            SyncCustomSizeReadout();
        }
        else
        {
            ActiveLayout = LayoutCalculator.Calculate(
                GetCurrentPaperSpecMm(),
                hardwareMargin,
                pageMargin,
                new ItemLayoutSettings(),
                105.0 / 148.5);
        }

        RenderVersion++;
        RelayCommand.RaiseCanExecuteChanged();
    }

    private void SaveSettings()
    {
        try
        {
            SettingsStore.Save(_settings);
        }
        catch
        {
            // Keep app responsive even if settings path is read-only.
        }
    }

    #endregion

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
