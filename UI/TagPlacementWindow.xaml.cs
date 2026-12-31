using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MaterialDesignThemes.Wpf;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SmartTags.ExternalEvents;

namespace SmartTags.UI
{
    public partial class TagPlacementWindow : Window
    {
        private const string ConfigFilePath = @"C:\ProgramData\RK Tools\SmartTags\config.json";
        private const string SelectedCategoryKey = "TagPlacementWindow.SelectedCategoryId";
        private const string SelectedTagTypeKey = "TagPlacementWindow.SelectedTagTypeName";
        private const string CardTagSelectionExpandedKey = "TagPlacementWindow.CardTagSelectionExpanded";
        private const string CardDirectionTagOverrideExpandedKey = "TagPlacementWindow.CardDirectionTagOverrideExpanded";
        private const string CardLeaderExpandedKey = "TagPlacementWindow.CardLeaderExpanded";
        private const string CardOrientationExpandedKey = "TagPlacementWindow.CardOrientationExpanded";
        private const string CardPlacementOptionsExpandedKey = "TagPlacementWindow.CardPlacementOptionsExpanded";
        private const string CardCollisionDetectionExpandedKey = "TagPlacementWindow.CardCollisionDetectionExpanded";
        private const string CardRetagNormalizeExpandedKey = "TagPlacementWindow.CardRetagNormalizeExpanded";
        private const string CardDetailLineAnnotationExpandedKey = "TagPlacementWindow.CardDetailLineAnnotationExpanded";
        private const string DetailLineItemTypeNameKey = "DetailLine.ItemTypeName";
        private const string DetailLineOffsetKey = "DetailLine.OffsetMillimeters";
        private const string DetailLineDirectionKey = "DetailLine.OffsetDirection";
        private const string DetailLineAlignKey = "DetailLine.AlignToLine";
        private const string LeaderLengthKey = "TagPlacementWindow.LeaderLength";
        private const string AngleKey = "TagPlacementWindow.Angle";
        private const string HasLeaderKey = "TagPlacementWindow.HasLeader";
        private const string LeaderTypeKey = "TagPlacementWindow.LeaderType";
        private const string OrientationKey = "TagPlacementWindow.Orientation";
        private const string DetectRotationKey = "TagPlacementWindow.DetectRotation";
        private const string AnchorPointKey = "TagPlacementWindow.AnchorPoint";
        private const string SkipIfTaggedKey = "TagPlacementWindow.SkipIfTagged";
        private const string IncludeLinksKey = "TagPlacementWindow.IncludeLinks";
        private const string PlacementDirectionKey = "TagPlacementWindow.PlacementDirection";
        private const string CollisionDetectionEnabledKey = "TagPlacementWindow.CollisionDetectionEnabled";
        private const string CollisionGapKey = "TagPlacementWindow.CollisionGap";
        private const string MinimumOffsetKey = "TagPlacementWindow.MinimumOffset";
        private const string RetagExecutionModeKey = "TagPlacementWindow.RetagExecutionMode";
        private const string DirectionKeywordKey = "TagPlacementWindow.DirectionKeyword";
        private const string SelectedPresetKey = "TagPlacementWindow.SelectedPreset";
        private const string WindowLeftKey = "TagPlacementWindow.WindowLeft";
        private const string WindowTopKey = "TagPlacementWindow.WindowTop";

        private readonly UIApplication _uiApplication;
        private readonly Dictionary<ElementId, List<TagTypeOption>> _tagTypesByCategory = new Dictionary<ElementId, List<TagTypeOption>>();
        private bool _isDarkMode = true;
        private ResourceDictionary _currentThemeDictionary;
        private readonly TagPlacementHandler _tagPlacementHandler;
        private readonly ExternalEvent _tagPlacementExternalEvent;
        private readonly RetagApplyHandler _retagApplyHandler;
        private readonly ExternalEvent _retagApplyExternalEvent;
        private readonly RetagConfirmationHandler _retagConfirmationHandler;
        private readonly ExternalEvent _retagConfirmationExternalEvent;
        private readonly ActiveSelectionTagHandler _activeSelectionHandler;
        private readonly ExternalEvent _activeSelectionExternalEvent;
        private readonly DetailLineAnnotationHandler _detailLineAnnotationHandler;
        private readonly ExternalEvent _detailLineAnnotationExternalEvent;
        private readonly ExternalEvent _refreshTagOptionsExternalEvent;
        private Document _tagOptionsDocument;
        private bool _isRefreshingTagOptions;
        private bool _isUpdatingPlacementDirection;
        private bool _isUpdatingRetagMode;
        private bool _isActiveSelectionModeActive;
        private ElementId _activeSelectionViewId;
        private bool _isDetailLineSelectionActive;
        private ElementId _detailLineSelectionViewId;
        private bool _isLoadingPreset;
        private bool _showPresetWithoutApplying;
        private bool _closeConfirmed;
        private string _restorePresetOnClose;
        private bool _isInitializing;

        // Status message notification (feedback line)
        private DispatcherTimer _statusTimer;

        public ObservableCollection<TagCategoryOption> TagCategories { get; } = new ObservableCollection<TagCategoryOption>();
        public ObservableCollection<TagTypeOption> TagTypes { get; } = new ObservableCollection<TagTypeOption>();
        public ObservableCollection<TagTypeOption> LeftTagTypes { get; } = new ObservableCollection<TagTypeOption>();
        public ObservableCollection<TagTypeOption> RightTagTypes { get; } = new ObservableCollection<TagTypeOption>();
        public ObservableCollection<TagTypeOption> UpTagTypes { get; } = new ObservableCollection<TagTypeOption>();
        public ObservableCollection<TagTypeOption> DownTagTypes { get; } = new ObservableCollection<TagTypeOption>();
        public ObservableCollection<LeaderTypeOption> LeaderTypes { get; } = new ObservableCollection<LeaderTypeOption>();
        public ObservableCollection<OrientationOption> OrientationOptions { get; } = new ObservableCollection<OrientationOption>();
        public ObservableCollection<string> Presets { get; } = new ObservableCollection<string>();

        public TagPlacementWindow(UIApplication app)
        {
            _uiApplication = app;
            _isInitializing = true;
            InitializeComponent();

            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            // The window sizes to its content; long content scrolls instead of growing past the screen.
            MaxHeight = SystemParameters.WorkArea.Height - 24;
            Closing += TagPlacementWindow_Closing;
            Closed += TagPlacementWindow_Closed;
            PreviewKeyDown += OnSheetPreviewKeyDown;

            DataContext = this;

            _tagPlacementHandler = new TagPlacementHandler();
            _tagPlacementHandler.OnStatusMessage = ShowStatusMessage;
            _tagPlacementExternalEvent = ExternalEvent.Create(_tagPlacementHandler);

            _retagApplyHandler = new RetagApplyHandler { OnCompleted = ShowRetagResult };
            _retagApplyExternalEvent = ExternalEvent.Create(_retagApplyHandler);

            _retagConfirmationHandler = new RetagConfirmationHandler { OnCompleted = ShowRetagResult };
            _retagConfirmationExternalEvent = ExternalEvent.Create(_retagConfirmationHandler);

            _activeSelectionHandler = new ActiveSelectionTagHandler { OnStatusMessage = ShowStatusMessage };
            _activeSelectionExternalEvent = ExternalEvent.Create(_activeSelectionHandler);

            _detailLineAnnotationHandler = new DetailLineAnnotationHandler();
            _detailLineAnnotationExternalEvent = ExternalEvent.Create(_detailLineAnnotationHandler);

            // Coming back to the window: another project may be active, or a tag family may have been loaded
            _refreshTagOptionsExternalEvent = ExternalEvent.Create(new RefreshTagOptionsHandler { OnRefresh = RefreshTagOptions });
            Activated += (s, e) => _refreshTagOptionsExternalEvent.Raise();

            InitializeLearning();

            LoadThemeState();
            LoadLeaderSettings();
            LoadPlacementDirection();
            LoadCollisionSettings();
            LoadRetagExecutionMode();
            LoadDirectionKeyword();
            LoadCardStates();
            LoadWindowPosition();
            LoadPresets();

            InitializeLeaderOptions();
            InitializeOrientationOptions();
            LoadPlacementOptions();
            LoadTagOptions(app.ActiveUIDocument?.Document);
            LoadDetailLineSettings();
            UpdateLeaderInputs();
            AutoApplyDirectionTagTypes();

            // Show window after initialization to avoid visible animation artifacts
            Loaded += (s, e) =>
            {
                // Load preset/saved selections AFTER window is loaded to ensure ComboBox bindings are ready
                // Use ContextIdle priority to ensure all layout is complete
                Dispatcher.BeginInvoke(new Action(() => 
                { 
                    // Show the preset the settings came from (its values are not re-applied)
                    LoadSelectedPreset();

                    // Restore the last session's category and tag type
                    ApplySavedCategorySelection();
                    // Wait for category to populate tag types, then restore saved selection
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        ApplySavedTagTypeSelection();
                        _isInitializing = false;
                    }), System.Windows.Threading.DispatcherPriority.Background);

                    Motion.Play(RootGrid, 0);
                }), System.Windows.Threading.DispatcherPriority.ContextIdle);
            };
        }

        private void InitializeLeaderOptions()
        {
            LeaderTypes.Clear();
            LeaderTypes.Add(new LeaderTypeOption("Attached end", true));
            LeaderTypes.Add(new LeaderTypeOption("Free end", false));
            LeaderTypeComboBox.SelectedIndex = 0;
        }

        private void InitializeOrientationOptions()
        {
            OrientationOptions.Clear();
            OrientationOptions.Add(new OrientationOption("Horizontal", TagOrientation.Horizontal));
            OrientationOptions.Add(new OrientationOption("Vertical", TagOrientation.Vertical));
            OrientationOptions.Add(new OrientationOption("Model", TagOrientation.AnyModelDirection));
            OrientationComboBox.SelectedIndex = 0;
        }

        private void LoadTagOptions(Document doc)
        {
            TagCategories.Clear();
            TagTypes.Clear();
            _tagTypesByCategory.Clear();
            _tagOptionsDocument = doc;

            if (doc != null)
            {
                var grouped = CollectTagSymbols(doc)
                    .GroupBy(symbol => symbol.Category.Id)
                    .OrderBy(group => group.First().Category.Name);

                foreach (var group in grouped)
                {
                    var category = group.First().Category;
                    var elementCategory = FindTaggedCategory(doc, category.Name);
                    var displayName = elementCategory != null ? elementCategory.Name : ToElementCategoryName(category.Name);
                    var elementCategoryId = elementCategory != null ? elementCategory.Id : ElementId.InvalidElementId;
                    TagCategories.Add(new TagCategoryOption(category.Id, elementCategoryId, displayName, category.Name));

                    var types = group
                        .OrderBy(symbol => symbol.Family?.Name)
                        .ThenBy(symbol => symbol.Name)
                        .Select(symbol => new TagTypeOption(symbol.Id, symbol.Family?.Name ?? string.Empty, symbol.Name))
                        .ToList();

                    _tagTypesByCategory[category.Id] = types;
                }
            }

            // Always add "Detail Lines" sentinel so users can annotate detail lines via this category
            var linesCatId = new ElementId(BuiltInCategory.OST_Lines);
            TagCategories.Add(new TagCategoryOption(linesCatId, linesCatId, "Detail Lines", string.Empty));

            // Add "Wires" sentinel when no wire tag families are loaded, so the wire annotation
            // workflow (treat wire as detail line) is always accessible
            var wireCatId = new ElementId(BuiltInCategory.OST_Wire);
            bool wireAlreadyPresent = TagCategories.Any(c => GetElementIdValue(c.ElementCategoryId) == (long)BuiltInCategory.OST_Wire);
            if (!wireAlreadyPresent)
                TagCategories.Add(new TagCategoryOption(wireCatId, wireCatId, "Wires", string.Empty));

            // Don't select category here - wait for Loaded event to ensure bindings are ready
        }

        private static List<FamilySymbol> CollectTagSymbols(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(symbol => symbol.Category != null && IsTagCategory(symbol.Category))
                .ToList();
        }

        /// <summary>
        /// Reloads the lists when another project is active or its tag types changed, and picks the same category and
        /// tag types again by name. Called by Revit through the external event.
        /// </summary>
        private void RefreshTagOptions(Document doc)
        {
            if (doc == null || _isInitializing || _isActiveSelectionModeActive || _isDetailLineSelectionActive)
            {
                return;
            }

            if (IsTagOptionsDocument(doc) && HasCurrentTagTypes(doc))
            {
                return;
            }

            var category = CategoryComboBox.SelectedItem as TagCategoryOption;
            var treatWireAsDetailLine = TreatWireAsDetailLineCheckBox.IsChecked == true;
            var tagTypeName = GetSelectedTypeName(TagTypeComboBox);
            var leftName = GetSelectedTypeName(LeftTagTypeComboBox);
            var rightName = GetSelectedTypeName(RightTagTypeComboBox);
            var upName = GetSelectedTypeName(UpTagTypeComboBox);
            var downName = GetSelectedTypeName(DownTagTypeComboBox);

            _isRefreshingTagOptions = true;
            try
            {
                LoadTagOptions(doc);

                // Tag categories are built in, so their ids are the same in every project
                CategoryComboBox.SelectedItem =
                    TagCategories.FirstOrDefault(option => option.TagCategoryId == category?.TagCategoryId) ??
                    TagCategories.FirstOrDefault(option => option.DisplayName == category?.DisplayName);
                if (TreatWireAsDetailLineCheckBox.Visibility == System.Windows.Visibility.Visible)
                {
                    TreatWireAsDetailLineCheckBox.IsChecked = treatWireAsDetailLine;
                }

                // A type that is missing here stays empty: another one in its place would tag with the wrong content
                TagTypeComboBox.SelectedItem = TagTypes.FirstOrDefault(option => option.DisplayName == tagTypeName);
            }
            finally
            {
                _isRefreshingTagOptions = false;
            }

            // Direction tag types chosen by hand override the keyword match
            var refreshedCategory = CategoryComboBox.SelectedItem as TagCategoryOption;
            if (refreshedCategory != null && (leftName ?? rightName ?? upName ?? downName) != null)
            {
                FillDirectionTagTypeLists(refreshedCategory.TagCategoryId);
            }

            AutoApplyDirectionTagTypes();
            SelectByName(LeftTagTypeComboBox, LeftTagTypes, leftName);
            SelectByName(RightTagTypeComboBox, RightTagTypes, rightName);
            SelectByName(UpTagTypeComboBox, UpTagTypes, upName);
            SelectByName(DownTagTypeComboBox, DownTagTypes, downName);

            if (tagTypeName != null && TagTypeComboBox.SelectedItem == null)
            {
                ShowStatusMessage($"'{tagTypeName}' is not loaded in this project. Choose a tag type.", true);
            }
        }

        private static string GetSelectedTypeName(System.Windows.Controls.ComboBox comboBox)
        {
            return (comboBox.SelectedItem as TagTypeOption)?.DisplayName;
        }

        private static void SelectByName(System.Windows.Controls.ComboBox comboBox, IEnumerable<TagTypeOption> options, string name)
        {
            var match = options.FirstOrDefault(option => option.DisplayName == name);
            if (match != null)
            {
                comboBox.SelectedItem = match;
            }
        }

        private bool HasCurrentTagTypes(Document doc)
        {
            var loaded = new HashSet<string>(_tagTypesByCategory.Values
                .SelectMany(types => types)
                .Select(type => $"{type.TypeId}|{type.DisplayName}"));

            return loaded.SetEquals(CollectTagSymbols(doc)
                .Select(symbol => new TagTypeOption(symbol.Id, symbol.Family?.Name ?? string.Empty, symbol.Name))
                .Select(type => $"{type.TypeId}|{type.DisplayName}"));
        }

        private bool IsTagOptionsDocument(Document doc)
        {
            return _tagOptionsDocument != null && _tagOptionsDocument.IsValidObject && _tagOptionsDocument.Equals(doc);
        }

        /// <summary>
        /// The ids in the lists belong to one project. False, with a notice, when another project became active and the
        /// lists are not reloaded yet.
        /// </summary>
        private bool CheckTagOptionsCurrent()
        {
            var doc = _uiApplication?.ActiveUIDocument?.Document;
            if (doc == null || IsTagOptionsDocument(doc))
            {
                return true; // Without a document the action itself says what is missing
            }

            _refreshTagOptionsExternalEvent.Raise();
            ShowNotice("Another project is active now. The tag types were reloaded for it: check the tag type and try again.");
            return false;
        }

        private static bool IsDetailLineCategory(TagCategoryOption option)
        {
            return option != null && option.DisplayName == "Detail Lines";
        }

        private bool IsWireCategory(TagCategoryOption option)
        {
            if (option == null) return false;
            return GetElementIdValue(option.ElementCategoryId) == (long)BuiltInCategory.OST_Wire;
        }

        private bool IsTreatedAsDetailLine(TagCategoryOption option)
        {
            if (IsDetailLineCategory(option)) return true;
            return IsWireCategory(option) && TreatWireAsDetailLineCheckBox?.IsChecked == true;
        }

        private void UpdateDetailLineControlsVisibility(bool isDetailLine)
        {
            var vis = isDetailLine ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            if (TagTypeLabelText != null)
                TagTypeLabelText.Text = isDetailLine ? "Detail item type" : "Tag family + type";
            if (IncludeLinksCheckBox != null)
                IncludeLinksCheckBox.Visibility = isDetailLine ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            if (DetailLineOffsetLabel != null) DetailLineOffsetLabel.Visibility = vis;
            if (DetailLineOffsetGrid != null) DetailLineOffsetGrid.Visibility = vis;
            if (DetailLineDirectionLabel != null) DetailLineDirectionLabel.Visibility = vis;
            if (DetailLineDirectionPanel != null) DetailLineDirectionPanel.Visibility = vis;
            if (DetailLineAlignToLineCheckBox != null) DetailLineAlignToLineCheckBox.Visibility = vis;
        }

        private void CategoryComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var option = e.AddedItems.Count > 0 ? e.AddedItems[0] as TagCategoryOption : null;
            TagTypes.Clear();
            // Direction tag types belong to the previous category; the keyword matches them again below
            LeftTagTypes.Clear();
            RightTagTypes.Clear();
            UpTagTypes.Clear();
            DownTagTypes.Clear();

            // Reset wire checkbox on every category change
            if (TreatWireAsDetailLineCheckBox != null)
            {
                TreatWireAsDetailLineCheckBox.IsChecked = false;
                TreatWireAsDetailLineCheckBox.Visibility = System.Windows.Visibility.Collapsed;
            }
            // A developer tool: only shown while a debugger is attached to Revit
            if (WireDiagnosticButton != null)
                WireDiagnosticButton.Visibility = IsWireCategory(option) && System.Diagnostics.Debugger.IsAttached
                    ? System.Windows.Visibility.Visible
                    : System.Windows.Visibility.Collapsed;

            if (option != null)
            {
                if (IsDetailLineCategory(option))
                {
                    var doc = _uiApplication?.ActiveUIDocument?.Document;
                    if (doc != null)
                    {
                        var symbols = new FilteredElementCollector(doc)
                            .OfClass(typeof(FamilySymbol))
                            .Cast<FamilySymbol>()
                            .Where(s => s.Category != null &&
                                        s.Category.Id == new ElementId(BuiltInCategory.OST_DetailComponents))
                            .OrderBy(s => s.Family?.Name)
                            .ThenBy(s => s.Name)
                            .ToList();

                        foreach (var sym in symbols)
                            TagTypes.Add(new TagTypeOption(sym.Id, sym.Family?.Name ?? string.Empty, sym.Name));

                        // Restore saved detail item type selection
                        var config = LoadConfig();
                        if (TryGetString(config, DetailLineItemTypeNameKey, out var savedName) && !string.IsNullOrWhiteSpace(savedName))
                        {
                            var match = TagTypes.FirstOrDefault(t => t.DisplayName == savedName);
                            if (match != null)
                            {
                                UpdateDetailLineControlsVisibility(true);
                                TagTypeComboBox.SelectedItem = match;
                                return;
                            }
                        }

                        UpdateDetailLineControlsVisibility(true);
                    }
                    else
                    {
                        UpdateDetailLineControlsVisibility(true);
                    }
                }
                else if (IsWireCategory(option))
                {
                    // Show the wire checkbox; populate with wire tag types for normal wire tagging
                    if (TreatWireAsDetailLineCheckBox != null)
                        TreatWireAsDetailLineCheckBox.Visibility = System.Windows.Visibility.Visible;

                    if (_tagTypesByCategory.TryGetValue(option.TagCategoryId, out var wireTypes))
                    {
                        foreach (var type in wireTypes)
                            TagTypes.Add(type);
                    }

                    UpdateDetailLineControlsVisibility(false);
                }
                else if (_tagTypesByCategory.TryGetValue(option.TagCategoryId, out var types))
                {
                    foreach (var type in types)
                        TagTypes.Add(type);

                    UpdateDetailLineControlsVisibility(false);
                }
                else
                {
                    UpdateDetailLineControlsVisibility(false);
                }
            }
            else
            {
                UpdateDetailLineControlsVisibility(false);
            }

            // Prevent WPF from auto-selecting the first item
            TagTypeComboBox.SelectedIndex = -1;

            // Don't auto-select anything during initialization, preset loading or a refresh
            if (!_isLoadingPreset && !_isInitializing && !_isRefreshingTagOptions)
            {
                ApplySavedTagTypeSelection();
            }

            AutoApplyDirectionTagTypes();
        }

        private void WireDiagnosticButton_Click(object sender, RoutedEventArgs e)
        {
            if (!ValidateDetailLineSettings()) return;
            ConfigureDetailLineHandler(null);
            _detailLineAnnotationHandler.DiagnosticMode = true;
            _detailLineAnnotationHandler.UseWireElements = true;
            _detailLineAnnotationExternalEvent.Raise();
        }

        private void TagTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // The direction variants belong to the chosen tag type
            if (TagTypeComboBox?.SelectedItem != null)
            {
                AutoApplyDirectionTagTypes();
            }
        }

        private void TreatWireAsDetailLine_Changed(object sender, RoutedEventArgs e)
        {            var categoryOption = CategoryComboBox?.SelectedItem as TagCategoryOption;
            if (!IsWireCategory(categoryOption)) return;

            TagTypes.Clear();

            if (IsTreatedAsDetailLine(categoryOption))
            {
                var doc = _uiApplication?.ActiveUIDocument?.Document;
                if (doc != null)
                {
                    var symbols = new FilteredElementCollector(doc)
                        .OfClass(typeof(FamilySymbol))
                        .Cast<FamilySymbol>()
                        .Where(s => s.Category != null &&
                                    s.Category.Id == new ElementId(BuiltInCategory.OST_DetailComponents))
                        .OrderBy(s => s.Family?.Name)
                        .ThenBy(s => s.Name)
                        .ToList();

                    foreach (var sym in symbols)
                        TagTypes.Add(new TagTypeOption(sym.Id, sym.Family?.Name ?? string.Empty, sym.Name));
                }

                UpdateDetailLineControlsVisibility(true);
            }
            else
            {
                if (_tagTypesByCategory.TryGetValue(categoryOption.TagCategoryId, out var types))
                {
                    foreach (var type in types)
                        TagTypes.Add(type);
                }

                UpdateDetailLineControlsVisibility(false);
            }

            TagTypeComboBox.SelectedIndex = TagTypes.Count > 0 ? 0 : -1;
        }

        private void LeaderLineCheckBox_Toggled(object sender, RoutedEventArgs e)
        {
            if (LeaderLineCheckBox == null || LeaderLengthTextBox == null || LeaderTypeComboBox == null)
            {
                return;
            }

            UpdateLeaderInputs();
        }

        private void UpdateLeaderInputs()
        {
            if (LeaderLineCheckBox == null || LeaderLengthTextBox == null || LeaderTypeComboBox == null)
            {
                return;
            }

            var enabled = LeaderLineCheckBox.IsChecked == true;
            // Leader length text box always enabled - value used for placement offset even when leader disabled
            LeaderTypeComboBox.IsEnabled = enabled;
            var opacity = enabled ? 1.0 : 0.5;
            LeaderTypeComboBox.Opacity = opacity;
        }

        private void Background_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            var dep = e.OriginalSource as DependencyObject;
            while (dep != null)
            {
                if (dep is GroupBox)
                {
                    return;
                }

                dep = VisualTreeHelper.GetParent(dep);
            }

            Keyboard.ClearFocus();
        }

        private void PlacementDirection_Checked(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingPlacementDirection)
            {
                return;
            }

            _isUpdatingPlacementDirection = true;

            var current = sender as CheckBox;
            var checkBoxes = new[]
            {
                PlacementUpCheckBox,
                PlacementRightCheckBox,
                PlacementDownCheckBox,
                PlacementLeftCheckBox
            };

            foreach (var checkBox in checkBoxes)
            {
                if (checkBox == null || checkBox == current)
                {
                    continue;
                }

                checkBox.IsChecked = false;
            }

            _isUpdatingPlacementDirection = false;
        }


        // A segment cannot be cleared by clicking it again: with nothing chosen the tool would still place to the right.
        private void PlacementDirection_Unchecked(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingPlacementDirection)
            {
                return;
            }

            if (PlacementUpCheckBox?.IsChecked != true && PlacementDownCheckBox?.IsChecked != true &&
                PlacementLeftCheckBox?.IsChecked != true && PlacementRightCheckBox?.IsChecked != true)
            {
                ((CheckBox)sender).IsChecked = true;
            }
        }

        // Same for the retag mode: with neither chosen, retag would silently ask for confirmation.
        private void RetagExecutionMode_Unchecked(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingRetagMode)
            {
                return;
            }

            if (RetagFullyAutomaticCheckBox?.IsChecked != true && RetagUserConfirmationCheckBox?.IsChecked != true)
            {
                ((CheckBox)sender).IsChecked = true;
            }
        }

        private void AnchorPoint_Checked(object sender, RoutedEventArgs e)
        {
            // Anchor point radio buttons handle mutual exclusivity automatically
        }

        private void CardExpander_Toggled(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded)
            {
                return;
            }

            // Window auto-resizes via SizeToContent=Height
            UpdateLayout();
        }

        private void SetPlacementDirection(PlacementDirection direction)
        {
            if (PlacementUpCheckBox == null || PlacementDownCheckBox == null || PlacementLeftCheckBox == null || PlacementRightCheckBox == null)
            {
                return;
            }

            _isUpdatingPlacementDirection = true;
            PlacementUpCheckBox.IsChecked = direction == PlacementDirection.Up;
            PlacementDownCheckBox.IsChecked = direction == PlacementDirection.Down;
            PlacementLeftCheckBox.IsChecked = direction == PlacementDirection.Left;
            PlacementRightCheckBox.IsChecked = direction == PlacementDirection.Right;
            _isUpdatingPlacementDirection = false;
        }

        private void TagAllButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsLearning)
            {
                TagAllLearned();
                return;
            }

            if (!CheckTagOptionsCurrent()) return;

            var categoryOption = CategoryComboBox?.SelectedItem as TagCategoryOption;
            if (IsTreatedAsDetailLine(categoryOption))
            {
                if (!ValidateDetailLineSettings()) return;
                SaveDetailLineSettings();
                ConfigureDetailLineHandler(null);
                _detailLineAnnotationExternalEvent.Raise();
                return;
            }

            if (!TryConfigureTagPlacement(false))
            {
                return;
            }

            _tagPlacementExternalEvent.Raise();
        }

        private void TagSelectedButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsLearning)
            {
                TagSelectedLearned();
                return;
            }

            if (!CheckTagOptionsCurrent()) return;

            var categoryOption = CategoryComboBox?.SelectedItem as TagCategoryOption;
            if (IsTreatedAsDetailLine(categoryOption))
            {
                if (!ValidateDetailLineSettings()) return;

                var uiDoc = _uiApplication?.ActiveUIDocument;
                if (uiDoc == null) return;

                var doc = uiDoc.Document;
                var selectionIds = uiDoc.Selection.GetElementIds();
                if (selectionIds == null || selectionIds.Count == 0)
                {
                    var elementTypeName = IsWireCategory(categoryOption) ? "wires" : "detail lines";
                    ShowNotice("Select " + elementTypeName + " in the view before using this button.");
                    return;
                }

                var filteredIds = new List<ElementId>();
                var isWireMode = IsWireCategory(categoryOption);
                foreach (var id in selectionIds)
                {
                    var elem = doc.GetElement(id);
                    if (isWireMode ? (elem is Autodesk.Revit.DB.Electrical.Wire) : (elem is DetailCurve))
                        filteredIds.Add(id);
                }

                if (filteredIds.Count == 0)
                {
                    var elementTypeName = isWireMode ? "wires" : "detail lines";
                    ShowNotice("No selected elements are " + elementTypeName + ".");
                    return;
                }

                SaveDetailLineSettings();
                ConfigureDetailLineHandler(filteredIds);
                _detailLineAnnotationExternalEvent.Raise();
                return;
            }

            if (!TryConfigureTagPlacement(true))
            {
                return;
            }

            _tagPlacementExternalEvent.Raise();
        }

        private bool TryConfigureTagPlacement(bool useSelection)
        {
            if (_uiApplication?.ActiveUIDocument == null)
            {
                ShowNotice("Open a document before placing tags.");
                return false;
            }

            var uiDoc = _uiApplication.ActiveUIDocument;
            var doc = uiDoc.Document;

            var categoryOption = CategoryComboBox?.SelectedItem as TagCategoryOption;
            if (categoryOption == null)
            {
                ShowNotice("Select a category to tag.");
                return false;
            }

            if (categoryOption.ElementCategoryId == ElementId.InvalidElementId)
            {
                ShowNotice("No matching element category found for this tag.");
                return false;
            }

            var tagTypeOption = TagTypeComboBox?.SelectedItem as TagTypeOption;
            if (tagTypeOption == null)
            {
                ShowNotice("Select a tag type.");
                return false;
            }

            if (!TryReadLayoutSettings(out var settings, out var settingsError))
            {
                ShowNotice(settingsError, NoticeKind.Warning);
                return false;
            }

            _tagPlacementHandler.CategoryId = categoryOption.ElementCategoryId;
            _tagPlacementHandler.Settings = settings;
            _tagPlacementHandler.SkipIfAlreadyTagged = SkipIfTaggedCheckBox?.IsChecked == true;
            _tagPlacementHandler.IncludeLinks = IncludeLinksCheckBox?.IsChecked == true;

            _tagPlacementHandler.TargetKeys = null;
            if (useSelection)
            {
                var selected = GetSelectedKeys(uiDoc)
                    .Where(key => _tagPlacementHandler.IncludeLinks || key.LinkId == ElementId.InvalidElementId)
                    .ToList();
                if (selected.Count == 0)
                {
                    ShowNotice("Select elements in the active view to tag.");
                    return false;
                }

                var matching = selected
                    .Where(key => Services.TagTarget.FromKey(doc, key)?.Element.Category?.Id == categoryOption.ElementCategoryId)
                    .ToList();
                if (matching.Count == 0)
                {
                    ShowNotice("No selected elements match the chosen category.");
                    return false;
                }

                _tagPlacementHandler.TargetKeys = matching;
            }

            return true;
        }

        /// <summary>The selected elements, including elements picked inside a link (see <see cref="Services.TagTarget.Key"/>).</summary>
        private static List<(ElementId LinkId, ElementId ElementId)> GetSelectedKeys(UIDocument uiDoc)
        {
            return uiDoc.Selection.GetElementIds()
                .Select(id => (LinkId: ElementId.InvalidElementId, ElementId: id))
                .Concat(uiDoc.Selection.GetReferences().Select(Services.TagTarget.GetKey))
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// Reads how tags should look and where they go. Tag all, Tag selected, Select and Retag all use these settings.
        /// </summary>
        private bool TryReadLayoutSettings(out Services.TagLayoutSettings settings, out string error)
        {
            settings = null;

            // The leader length sets the distance even when the leader line is off
            if (!TryParseLength(LeaderLengthTextBox?.Text, out var leaderLength, out error) ||
                !TryParseAngle(AngleTextBox?.Text, out var angleRadians, out error) ||
                !TryParseMillimeters(MinimumOffsetTextBox?.Text, out var minimumOffsetMm, out error))
            {
                return false;
            }

            var collisionGapMm = 1.0;
            var avoidCollisions = CollisionDetectionCheckBox?.IsChecked == true;
            if (avoidCollisions && !TryParseCollisionGap(CollisionGapTextBox?.Text, out collisionGapMm, out error))
            {
                return false;
            }

            var leaderEndCondition = GetLeaderEndCondition();
            settings = new Services.TagLayoutSettings
            {
                TagTypeId = (TagTypeComboBox?.SelectedItem as TagTypeOption)?.TypeId ?? ElementId.InvalidElementId,
                TagCategoryId = (CategoryComboBox?.SelectedItem as TagCategoryOption)?.TagCategoryId ?? ElementId.InvalidElementId,
                DirectionResolver = GetDirectionResolver(),
                Direction = GetPlacementDirection(),
                DetectElementRotation = DetectRotationCheckBox?.IsChecked == true,
                AnchorPoint = GetAnchorPoint(),
                HasLeader = LeaderLineCheckBox?.IsChecked == true,
                AttachedLength = leaderEndCondition == LeaderEndCondition.Attached ? leaderLength : 0,
                FreeLength = leaderEndCondition == LeaderEndCondition.Attached ? 0 : leaderLength,
                LeaderEndCondition = leaderEndCondition,
                Orientation = (OrientationComboBox?.SelectedItem as OrientationOption)?.Orientation ?? TagOrientation.Horizontal,
                Angle = angleRadians,
                MinimumOffsetMillimeters = minimumOffsetMm,
                EnableCollisionDetection = avoidCollisions,
                CollisionGapMillimeters = collisionGapMm
            };
            return true;
        }

        private PlacementDirection GetPlacementDirection()
        {
            if (PlacementUpCheckBox?.IsChecked == true)
            {
                return PlacementDirection.Up;
            }

            if (PlacementDownCheckBox?.IsChecked == true)
            {
                return PlacementDirection.Down;
            }

            if (PlacementLeftCheckBox?.IsChecked == true)
            {
                return PlacementDirection.Left;
            }

            if (PlacementRightCheckBox?.IsChecked == true)
            {
                return PlacementDirection.Right;
            }

            return PlacementDirection.Right;
        }

        private RadioButton[] GetAnchorRadios()
        {
            // Same order as the AnchorPoint enum
            return new[]
            {
                AnchorCenterRadio, AnchorTopLeftRadio, AnchorTopCenterRadio, AnchorTopRightRadio, AnchorLeftCenterRadio,
                AnchorRightCenterRadio, AnchorBottomLeftRadio, AnchorBottomCenterRadio, AnchorBottomRightRadio
            };
        }

        private Services.AnchorPoint GetAnchorPoint()
        {
            var radios = GetAnchorRadios();
            for (int i = 0; i < radios.Length; i++)
            {
                if (radios[i]?.IsChecked == true)
                {
                    return (Services.AnchorPoint)i;
                }
            }

            return Services.AnchorPoint.Center;
        }

        private void SetAnchorPoint(Services.AnchorPoint anchorPoint)
        {
            var radio = GetAnchorRadios()[(int)anchorPoint];
            if (radio != null)
            {
                radio.IsChecked = true;
            }
        }

        private LeaderEndCondition GetLeaderEndCondition()
        {
            var leaderType = LeaderTypeComboBox?.SelectedItem as LeaderTypeOption;
            return leaderType == null || leaderType.IsAttachedEnd ? LeaderEndCondition.Attached : LeaderEndCondition.Free;
        }

        private bool TryParseLength(string text, out double length, out string error)
        {
            length = 0;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            var units = _uiApplication?.ActiveUIDocument?.Document?.GetUnits();
            if (units == null)
            {
                error = "Unable to read document units.";
                return false;
            }

            if (!UnitFormatUtils.TryParse(units, SpecTypeId.Length, text, out length))
            {
                error = $"Invalid length value: {text}";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Reads a field labelled mm: a plain number is millimetres whatever the project units are, and a number with a
        /// unit (such as 30 cm) is converted.
        /// </summary>
        private bool TryParseMillimeters(string text, out double millimeters, out string error)
        {
            error = string.Empty;
            if (!double.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out millimeters))
            {
                if (!TryParseLength(text, out var feet, out error))
                {
                    return false;
                }

                millimeters = feet * 304.8;
            }

            if (millimeters < 0)
            {
                error = $"Invalid length value: {text}";
                return false;
            }

            return true;
        }

        private bool TryParseAngle(string text, out double angle, out string error)
        {
            angle = 0;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            var units = _uiApplication?.ActiveUIDocument?.Document?.GetUnits();
            if (units == null)
            {
                error = "Unable to read document units.";
                return false;
            }

            if (!UnitFormatUtils.TryParse(units, SpecTypeId.Angle, text, out angle))
            {
                error = $"Invalid angle value: {text}";
                return false;
            }

            return true;
        }

        private static bool IsTagCategory(Category category)
        {
            if (category == null)
            {
                return false;
            }

            if (category.CategoryType != CategoryType.Annotation)
            {
                return false;
            }

            var parent = category.Parent;
            if (parent != null)
            {
                var parentId = GetElementIdValue(parent.Id);
                if (parentId == (long)BuiltInCategory.OST_Tags)
                {
                    return true;
                }
            }

            var name = category.Name ?? string.Empty;
            return name.EndsWith(" Tags", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(" Tag", StringComparison.OrdinalIgnoreCase);
        }

        private static string ToElementCategoryName(string tagCategoryName)
        {
            if (string.IsNullOrWhiteSpace(tagCategoryName))
            {
                return tagCategoryName;
            }

            var name = tagCategoryName.Trim();
            if (name.EndsWith(" Tags", StringComparison.OrdinalIgnoreCase))
            {
                return name.Substring(0, name.Length - 5);
            }

            if (name.EndsWith(" Tag", StringComparison.OrdinalIgnoreCase))
            {
                return name.Substring(0, name.Length - 4);
            }

            return name;
        }

        private static Category FindTaggedCategory(Document doc, string tagCategoryName)
        {
            if (doc == null || string.IsNullOrWhiteSpace(tagCategoryName))
            {
                return null;
            }

            var baseName = ToElementCategoryName(tagCategoryName);
            var categories = doc.Settings?.Categories;
            if (categories == null)
            {
                return null;
            }

            var candidates = categories
                .Cast<Category>()
                .Where(cat => cat.CategoryType != CategoryType.Annotation)
                .ToList();

            var match = candidates
                .FirstOrDefault(cat => string.Equals(cat.Name, baseName, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                return match;
            }

            if (!baseName.EndsWith("s", StringComparison.OrdinalIgnoreCase))
            {
                match = candidates
                    .FirstOrDefault(cat => string.Equals(cat.Name, baseName + "s", StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return match;
                }
            }

            if (!baseName.EndsWith("es", StringComparison.OrdinalIgnoreCase))
            {
                match = candidates
                    .FirstOrDefault(cat => string.Equals(cat.Name, baseName + "es", StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return match;
                }
            }

            return candidates
                .FirstOrDefault(cat => cat.Name.IndexOf(baseName, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static long GetElementIdValue(ElementId id)
        {
#if NET8_0_OR_GREATER
            return id.Value;
#else
#pragma warning disable CS0618
            return id.IntegerValue;
#pragma warning restore CS0618
#endif
        }

        private void LoadTheme()
        {
            try
            {
                // From this very build: every Debug build has its own assembly name (see SmartTags.csproj)
                var assemblyName = typeof(TagPlacementWindow).Assembly.GetName().Name;
                var themeFile = _isDarkMode ? "DarkTheme.xaml" : "LightTheme.xaml";
                var themeUri = new Uri($"/{assemblyName};component/UI/Themes/{themeFile}", UriKind.Relative);

                var newDict = new ResourceDictionary { Source = themeUri };

                // Remove the palette applied before, plus the default palette merged from XAML at parse time.
                if (_currentThemeDictionary != null)
                {
                    Resources.MergedDictionaries.Remove(_currentThemeDictionary);
                }
                foreach (var palette in Resources.MergedDictionaries.Where(IsPaletteDictionary).ToList())
                {
                    Resources.MergedDictionaries.Remove(palette);
                }

                Resources.MergedDictionaries.Insert(0, newDict);
                _currentThemeDictionary = newDict;
            }
            catch (Exception ex)
            {
                ShowNotice($"Error loading theme: {ex.Message}", NoticeKind.Error);
            }

            UpdateThemeButton();
        }

        private static bool IsPaletteDictionary(ResourceDictionary dictionary)
        {
            var source = dictionary.Source?.OriginalString;
            return source != null && (source.EndsWith("/DarkTheme.xaml") || source.EndsWith("/LightTheme.xaml"));
        }

        private void UpdateThemeButton()
        {
            if (ThemeIcon == null)
            {
                return;
            }

            ThemeIcon.Kind = _isDarkMode ? PackIconKind.WeatherNight : PackIconKind.WhiteBalanceSunny;
            ThemeButton.ToolTip = _isDarkMode ? "Dark appearance (switch to light)" : "Light appearance (switch to dark)";
        }

        private void ToggleTheme_Click(object sender, RoutedEventArgs e)
        {
            _isDarkMode = !_isDarkMode;
            LoadTheme();
            SaveThemeState();
        }

        private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

        private void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

        private void LoadThemeState()
        {
            try
            {
                var config = LoadConfig();
                if (TryGetBool(config, "IsDarkMode", out var isDark))
                {
                    _isDarkMode = isDark;
                }
            }
            catch (Exception)
            {
            }

            LoadTheme();
        }

        private void SaveThemeState()
        {
            try
            {
                var config = LoadConfig();
                config["IsDarkMode"] = _isDarkMode;
                SaveConfig(config);
            }
            catch (Exception ex)
            {
                ShowNotice($"Failed to save settings: {ex.Message}", NoticeKind.Error);
            }
        }

        /// <summary>
        /// Closing with settings that differ from the shown preset asks what to do with the changes, like switching
        /// presets: Save stores them in the preset, Don't save restores the preset's values (so the next session
        /// starts from the preset), Cancel keeps the window open.
        /// </summary>
        private void TagPlacementWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_closeConfirmed)
            {
                return;
            }

            // Another sheet is waiting for an answer: that comes first.
            if (SheetHost.Visibility == System.Windows.Visibility.Visible)
            {
                e.Cancel = true;
                return;
            }

            var presetName = PresetComboBox?.SelectedItem as string;
            if (string.IsNullOrEmpty(presetName) || !HasUnsavedChanges(presetName))
            {
                return;
            }

            e.Cancel = true;
            ShowSheet($"Save changes to '{presetName}'?",
                $"The current settings differ from the preset '{presetName}'.",
                NoticeKind.Warning, "Save", "Cancel", null,
                (save, _) =>
                {
                    if (!save)
                    {
                        return; // Cancel: keep the window open
                    }

                    SavePreset(presetName, false);
                    CloseConfirmed();
                },
                "Don't save", () =>
                {
                    // The session settings are written from the preset after the regular save on close
                    _restorePresetOnClose = presetName;
                    CloseConfirmed();
                });
        }

        /// <summary>
        /// Preset value name to session setting key, for "Don't save" on close: the next session then starts from the
        /// preset exactly as it is stored, including values that are not saved on close (detail lines).
        /// </summary>
        private static readonly KeyValuePair<string, string>[] PresetToSessionKeys =
        {
            new KeyValuePair<string, string>("CategoryId", SelectedCategoryKey),
            new KeyValuePair<string, string>("TagTypeName", SelectedTagTypeKey),
            new KeyValuePair<string, string>("DirectionKeyword", DirectionKeywordKey),
            new KeyValuePair<string, string>("HasLeader", HasLeaderKey),
            new KeyValuePair<string, string>("LeaderLength", LeaderLengthKey),
            new KeyValuePair<string, string>("LeaderType", LeaderTypeKey),
            new KeyValuePair<string, string>("Orientation", OrientationKey),
            new KeyValuePair<string, string>("Angle", AngleKey),
            new KeyValuePair<string, string>("DetectElementRotation", DetectRotationKey),
            new KeyValuePair<string, string>("PlacementDirection", PlacementDirectionKey),
            new KeyValuePair<string, string>("AnchorPoint", AnchorPointKey),
            new KeyValuePair<string, string>("EnableCollisionDetection", CollisionDetectionEnabledKey),
            new KeyValuePair<string, string>("CollisionGap", CollisionGapKey),
            new KeyValuePair<string, string>("MinimumOffset", MinimumOffsetKey),
            new KeyValuePair<string, string>("RetagFullyAutomatic", RetagExecutionModeKey),
            new KeyValuePair<string, string>("SkipIfTagged", SkipIfTaggedKey),
            new KeyValuePair<string, string>("IncludeLinks", IncludeLinksKey),
            new KeyValuePair<string, string>("DetailLineItemTypeName", DetailLineItemTypeNameKey),
            new KeyValuePair<string, string>("DetailLineOffset", DetailLineOffsetKey),
            new KeyValuePair<string, string>("DetailLineDirection", DetailLineDirectionKey),
            new KeyValuePair<string, string>("DetailLineAlignToLine", DetailLineAlignKey)
        };

        private void WritePresetToSession(string presetName)
        {
            try
            {
                var config = LoadConfig();
                var preset = GetStoredPresets(config)?[presetName] as JObject;
                if (preset == null)
                {
                    return;
                }

                foreach (var pair in PresetToSessionKeys)
                {
                    var value = preset[pair.Key] as JValue;
                    if (value != null)
                    {
                        config[pair.Value] = value.Value;
                    }
                }

                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private void CloseConfirmed()
        {
            _closeConfirmed = true;
            Close();
        }

        private void TagPlacementWindow_Closed(object sender, EventArgs e)
        {
            SaveSelectedCategory();
            SaveSelectedTagType();
            SaveLeaderSettings();
            SavePlacementDirection();
            SavePlacementOptions();
            SaveCollisionSettings();
            SaveRetagExecutionMode();
            SaveCardStates();
            SaveWindowPosition();
            if (_restorePresetOnClose != null)
            {
                WritePresetToSession(_restorePresetOnClose);
            }
            _statusTimer?.Stop();
        }

        /// <summary>
        /// Display a temporary status message in the feedback line above the action bar: 5 seconds for a success,
        /// 10 seconds for something that needs attention
        /// </summary>
        private void ShowStatusMessage(string message, bool needsAttention = false)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            Dispatcher.Invoke(() =>
            {
                // Stop any existing timer
                _statusTimer?.Stop();

                StatusText.Text = message;
                StatusIcon.Kind = needsAttention ? PackIconKind.AlertOutline : PackIconKind.CheckCircleOutline;
                StatusIcon.SetResourceReference(ForegroundProperty, needsAttention ? "Status.Warning" : "Status.Ok");
                StatusLine.Visibility = System.Windows.Visibility.Visible;
                Motion.Play(StatusLine, 4);

                // Hide the feedback line again
                _statusTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(needsAttention ? 10 : 5)
                };
                _statusTimer.Tick += (s, e) =>
                {
                    StatusLine.Visibility = System.Windows.Visibility.Collapsed;
                    _statusTimer.Stop();
                };
                _statusTimer.Start();
            });
        }

        // ------------------------------------------------------------------ sheet

        private enum NoticeKind
        {
            Info,
            Warning,
            Error
        }

        private Action<bool, string> _sheetClosed;
        private Action _sheetTertiaryChosen;
        private IInputElement _focusBeforeSheet;

        /// <summary>
        /// Shows a message in the in-window sheet (replaces MessageBox). Safe to call from any thread.
        /// </summary>
        private void ShowNotice(string message, NoticeKind kind = NoticeKind.Info, string title = null)
        {
            ShowSheet(title, message, kind, "OK", null, null, null);
        }

        /// <summary>
        /// Shows the sheet over the window content. With <paramref name="secondaryText"/> it asks a question
        /// (Esc = secondary); with <paramref name="inputPlaceholder"/> it also collects a line of text, and the
        /// primary button stays disabled until the text is not empty.
        /// </summary>
        private void ShowSheet(string title, string message, NoticeKind kind, string primaryText, string secondaryText,
            string inputPlaceholder, Action<bool, string> onClosed, string tertiaryText = null, Action onTertiary = null)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => ShowSheet(title, message, kind, primaryText, secondaryText, inputPlaceholder, onClosed, tertiaryText, onTertiary)));
                return;
            }

            if (SheetHost.Visibility != System.Windows.Visibility.Visible)
            {
                _focusBeforeSheet = Keyboard.FocusedElement;
            }

            _sheetClosed = onClosed;
            _sheetTertiaryChosen = onTertiary;

            SheetTitle.Text = title ?? string.Empty;
            SheetTitle.Visibility = string.IsNullOrEmpty(title) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            SheetMessage.Text = message ?? string.Empty;
            SheetMessage.Visibility = string.IsNullOrEmpty(message) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;

            switch (kind)
            {
                case NoticeKind.Error:
                    SheetIcon.Kind = PackIconKind.AlertCircleOutline;
                    SheetIcon.SetResourceReference(ForegroundProperty, "Status.Error");
                    break;
                case NoticeKind.Warning:
                    SheetIcon.Kind = PackIconKind.AlertOutline;
                    SheetIcon.SetResourceReference(ForegroundProperty, "Status.Warning");
                    break;
                default:
                    SheetIcon.Kind = secondaryText != null ? PackIconKind.HelpCircleOutline : PackIconKind.InformationOutline;
                    SheetIcon.SetResourceReference(ForegroundProperty, "Accent.Text");
                    break;
            }

            SheetPrimary.Content = primaryText;
            SheetPrimary.IsEnabled = true;
            SheetSecondary.Content = secondaryText;
            SheetSecondary.Visibility = secondaryText != null ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            SheetTertiary.Content = tertiaryText;
            SheetTertiary.Visibility = tertiaryText != null ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

            var hasInput = inputPlaceholder != null;
            SheetInput.Visibility = hasInput ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            SheetInput.Tag = inputPlaceholder;
            SheetInput.Text = string.Empty;
            SheetPrimary.IsEnabled = !hasInput;

            SheetHost.Visibility = System.Windows.Visibility.Visible;
            // The sheet drops from the title area (where the window's commands live) and returns there.
            Motion.Play(SheetCard, -10);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (hasInput) SheetInput.Focus();
                else SheetPrimary.Focus();
            }), DispatcherPriority.Input);
        }

        private void CloseSheet(bool primary, bool tertiary = false)
        {
            if (SheetHost.Visibility != System.Windows.Visibility.Visible)
            {
                return;
            }

            var callback = _sheetClosed;
            var tertiaryCallback = _sheetTertiaryChosen;
            var text = SheetInput.Text?.Trim();
            _sheetClosed = null;
            _sheetTertiaryChosen = null;
            SheetHost.Visibility = System.Windows.Visibility.Collapsed;

            var restore = _focusBeforeSheet as UIElement;
            _focusBeforeSheet = null;
            if (restore != null && restore.IsVisible && restore.IsEnabled)
            {
                restore.Focus();
            }

            if (tertiary)
            {
                tertiaryCallback?.Invoke();
            }
            else
            {
                callback?.Invoke(primary, text);
            }
        }

        private void SheetTertiary_Click(object sender, RoutedEventArgs e) => CloseSheet(false, true);

        private void OnSheetPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (SheetHost.Visibility != System.Windows.Visibility.Visible)
            {
                return;
            }

            if (e.Key == Key.Escape)
            {
                CloseSheet(false);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && !(Keyboard.FocusedElement is Button))
            {
                if (SheetPrimary.IsEnabled) CloseSheet(true);
                e.Handled = true;
            }
        }

        private void SheetPrimary_Click(object sender, RoutedEventArgs e) => CloseSheet(true);

        private void SheetSecondary_Click(object sender, RoutedEventArgs e) => CloseSheet(false);

        private void SheetInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (SheetInput.Visibility == System.Windows.Visibility.Visible)
            {
                SheetPrimary.IsEnabled = !string.IsNullOrWhiteSpace(SheetInput.Text);
            }
        }

        // Clicks on the dimmed content do nothing (the sheet needs an answer); they must not reach the controls.
        private void Scrim_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

        private void LoadCardStates()
        {
            if (TagSelectionExpander == null)
            {
                return;
            }

            var config = LoadConfig();

            if (TryGetBool(config, CardTagSelectionExpandedKey, out var tagSelectionExpanded))
            {
                TagSelectionExpander.IsExpanded = tagSelectionExpanded;
            }

            if (TryGetBool(config, CardDirectionTagOverrideExpandedKey, out var directionTagOverrideExpanded))
            {
                DirectionTagOverrideExpander.IsExpanded = directionTagOverrideExpanded;
            }

            if (TryGetBool(config, CardPlacementOptionsExpandedKey, out var placementOptionsExpanded))
            {
                PlacementOptionsExpander.IsExpanded = placementOptionsExpanded;
            }

            if (TryGetBool(config, CardCollisionDetectionExpandedKey, out var collisionDetectionExpanded))
            {
                CollisionDetectionExpander.IsExpanded = collisionDetectionExpanded;
            }

            if (TryGetBool(config, CardRetagNormalizeExpandedKey, out var retagNormalizeExpanded))
            {
                RetagNormalizeExpander.IsExpanded = retagNormalizeExpanded;
            }
        }

        private void SaveCardStates()
        {
            if (TagSelectionExpander == null)
            {
                return;
            }

            try
            {
                var config = LoadConfig();
                config[CardTagSelectionExpandedKey] = TagSelectionExpander.IsExpanded;
                config[CardDirectionTagOverrideExpandedKey] = DirectionTagOverrideExpander.IsExpanded;
                config[CardPlacementOptionsExpandedKey] = PlacementOptionsExpander.IsExpanded;
                config[CardCollisionDetectionExpandedKey] = CollisionDetectionExpander.IsExpanded;
                config[CardRetagNormalizeExpandedKey] = RetagNormalizeExpander.IsExpanded;
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private Dictionary<string, object> LoadConfig()
        {
            try
            {
                if (File.Exists(ConfigFilePath))
                {
                    var json = File.ReadAllText(ConfigFilePath);
                    var config = JsonConvert.DeserializeObject<Dictionary<string, object>>(json);
                    if (config != null)
                    {
                        return config;
                    }
                }
            }
            catch (Exception)
            {
            }

            return new Dictionary<string, object>();
        }

        private void SaveConfig(Dictionary<string, object> config)
        {
            var dir = Path.GetDirectoryName(ConfigFilePath);
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(ConfigFilePath, JsonConvert.SerializeObject(config, Formatting.Indented));
        }

        private void LoadLeaderSettings()
        {
            if (LeaderLengthTextBox == null || AngleTextBox == null)
            {
                return;
            }

            var config = LoadConfig();

            if (TryGetString(config, LeaderLengthKey, out var leaderLength))
            {
                LeaderLengthTextBox.Text = string.IsNullOrWhiteSpace(leaderLength) ? "0" : leaderLength;
            }
            else
            {
                LeaderLengthTextBox.Text = "0";
            }

            if (TryGetString(config, AngleKey, out var angle))
            {
                AngleTextBox.Text = string.IsNullOrWhiteSpace(angle) ? "0" : angle;
            }
            else
            {
                AngleTextBox.Text = "0";
            }
        }

        private void SaveLeaderSettings()
        {
            if (LeaderLengthTextBox == null || AngleTextBox == null)
            {
                return;
            }

            try
            {
                var config = LoadConfig();
                var leaderLength = string.IsNullOrWhiteSpace(LeaderLengthTextBox.Text) ? "0" : LeaderLengthTextBox.Text.Trim();
                var angle = string.IsNullOrWhiteSpace(AngleTextBox.Text) ? "0" : AngleTextBox.Text.Trim();

                config[LeaderLengthKey] = leaderLength;
                config[AngleKey] = angle;
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        /// Restores the placement options not covered by the leader/direction/collision settings.
        /// Runs after the leader and orientation lists are filled.
        /// </summary>
        private void LoadPlacementOptions()
        {
            var config = LoadConfig();

            if (TryGetBool(config, HasLeaderKey, out var hasLeader))
            {
                LeaderLineCheckBox.IsChecked = hasLeader;
            }

            if (TryGetString(config, LeaderTypeKey, out var leaderType))
            {
                var match = LeaderTypes.FirstOrDefault(option => option.Name == leaderType);
                if (match != null)
                {
                    LeaderTypeComboBox.SelectedItem = match;
                }
            }

            if (TryGetString(config, OrientationKey, out var orientation))
            {
                var match = OrientationOptions.FirstOrDefault(option => option.Name == orientation);
                if (match != null)
                {
                    OrientationComboBox.SelectedItem = match;
                }
            }

            if (TryGetBool(config, DetectRotationKey, out var detectRotation))
            {
                DetectRotationCheckBox.IsChecked = detectRotation;
            }

            if (TryGetString(config, AnchorPointKey, out var anchor) && Enum.TryParse<Services.AnchorPoint>(anchor, true, out var anchorPoint))
            {
                SetAnchorPoint(anchorPoint);
            }

            if (TryGetBool(config, SkipIfTaggedKey, out var skipIfTagged))
            {
                SkipIfTaggedCheckBox.IsChecked = skipIfTagged;
            }

            if (TryGetBool(config, IncludeLinksKey, out var includeLinks))
            {
                IncludeLinksCheckBox.IsChecked = includeLinks;
            }
        }

        private void SavePlacementOptions()
        {
            try
            {
                var config = LoadConfig();
                config[HasLeaderKey] = LeaderLineCheckBox?.IsChecked == true;
                config[LeaderTypeKey] = (LeaderTypeComboBox?.SelectedItem as LeaderTypeOption)?.Name ?? "Attached end";
                config[OrientationKey] = (OrientationComboBox?.SelectedItem as OrientationOption)?.Name ?? "Horizontal";
                config[DetectRotationKey] = DetectRotationCheckBox?.IsChecked == true;
                config[AnchorPointKey] = GetAnchorPoint().ToString();
                config[SkipIfTaggedKey] = SkipIfTaggedCheckBox?.IsChecked == true;
                config[IncludeLinksKey] = IncludeLinksCheckBox?.IsChecked == true;
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private void LoadPlacementDirection()
        {
            if (PlacementUpCheckBox == null || PlacementDownCheckBox == null || PlacementLeftCheckBox == null || PlacementRightCheckBox == null)
            {
                return;
            }

            var config = LoadConfig();
            PlacementDirection direction = PlacementDirection.Right;

            if (TryGetString(config, PlacementDirectionKey, out var value))
            {
                PlacementDirection parsed;
                if (Enum.TryParse(value, true, out parsed))
                {
                    direction = parsed;
                }
            }

            SetPlacementDirection(direction);
        }

        private void SavePlacementDirection()
        {
            if (PlacementUpCheckBox == null || PlacementDownCheckBox == null || PlacementLeftCheckBox == null || PlacementRightCheckBox == null)
            {
                return;
            }

            try
            {
                var config = LoadConfig();
                config[PlacementDirectionKey] = GetPlacementDirection().ToString();
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private void ApplySavedCategorySelection()
        {
            if (TagCategories.Count == 0)
            {
                return;
            }

            var savedCategoryId = GetSavedCategoryId();
            if (savedCategoryId.HasValue)
            {
                var matched = TagCategories.FirstOrDefault(option =>
                    GetElementIdValue(option.TagCategoryId) == savedCategoryId.Value);
                if (matched != null)
                {
                    CategoryComboBox.SelectedItem = matched;
                    return;
                }
            }

            CategoryComboBox.SelectedIndex = 0;
        }

        private long? GetSavedCategoryId()
        {
            var config = LoadConfig();
            if (TryGetLong(config, SelectedCategoryKey, out var saved))
            {
                return saved;
            }

            return null;
        }

        private void SaveSelectedCategory()
        {
            TagCategoryOption option = null;
            if (CategoryComboBox != null)
            {
                option = CategoryComboBox.SelectedItem as TagCategoryOption;
            }

            if (option == null)
            {
                return;
            }

            try
            {
                var config = LoadConfig();
                config[SelectedCategoryKey] = GetElementIdValue(option.TagCategoryId);
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private void ApplySavedTagTypeSelection()
        {
            if (TagTypes.Count == 0)
            {
                return;
            }

            var savedTagTypeName = GetSavedTagTypeName();
            if (!string.IsNullOrWhiteSpace(savedTagTypeName))
            {
                // Find the index of the matching tag type
                for (int i = 0; i < TagTypes.Count; i++)
                {
                    if (TagTypes[i].DisplayName == savedTagTypeName)
                    {
                        TagTypeComboBox.SelectedIndex = i;
                        TagTypeComboBox.UpdateLayout(); // Force WPF to update display
                        return;
                    }
                }
            }

            // No saved tag type or not found - select first
            TagTypeComboBox.SelectedIndex = 0;
        }

        private string GetSavedTagTypeName()
        {
            var config = LoadConfig();
            if (TryGetString(config, SelectedTagTypeKey, out var saved))
            {
                return saved;
            }

            return null;
        }

        private void SaveSelectedTagType()
        {
            TagTypeOption option = null;
            if (TagTypeComboBox != null)
            {
                option = TagTypeComboBox.SelectedItem as TagTypeOption;
            }

            if (option == null)
            {
                return;
            }

            try
            {
                var config = LoadConfig();
                config[SelectedTagTypeKey] = option.DisplayName;
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private void CollisionDetectionCheckBox_Toggled(object sender, RoutedEventArgs e)
        {
            if (CollisionGapTextBox != null)
            {
                var enabled = CollisionDetectionCheckBox?.IsChecked == true;
                CollisionGapTextBox.IsEnabled = enabled;
                CollisionGapTextBox.Opacity = enabled ? 1.0 : 0.5;
            }
        }

        private bool TryParseCollisionGap(string text, out double gapMm, out string error)
        {
            gapMm = 1.0;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out gapMm))
            {
                error = $"Invalid gap value: {text}";
                return false;
            }

            if (gapMm < 0 || gapMm > 1000)
            {
                error = "Gap must be between 0 and 1000mm.";
                return false;
            }

            return true;
        }

        private void LoadCollisionSettings()
        {
            if (CollisionDetectionCheckBox == null || CollisionGapTextBox == null || MinimumOffsetTextBox == null)
            {
                return;
            }

            var config = LoadConfig();

            if (TryGetBool(config, CollisionDetectionEnabledKey, out var enabled))
            {
                CollisionDetectionCheckBox.IsChecked = enabled;
            }

            if (TryGetString(config, CollisionGapKey, out var gap))
            {
                CollisionGapTextBox.Text = string.IsNullOrWhiteSpace(gap) ? "1" : gap;
            }
            else
            {
                CollisionGapTextBox.Text = "1";
            }

            if (TryGetString(config, MinimumOffsetKey, out var offset))
            {
                MinimumOffsetTextBox.Text = string.IsNullOrWhiteSpace(offset) ? "300" : offset;
            }
            else
            {
                MinimumOffsetTextBox.Text = "300";
            }

            CollisionDetectionCheckBox_Toggled(null, null);
        }

        private void SaveCollisionSettings()
        {
            if (CollisionDetectionCheckBox == null || CollisionGapTextBox == null || MinimumOffsetTextBox == null)
            {
                return;
            }

            try
            {
                var config = LoadConfig();
                config[CollisionDetectionEnabledKey] = CollisionDetectionCheckBox.IsChecked == true;
                config[CollisionGapKey] = string.IsNullOrWhiteSpace(CollisionGapTextBox.Text) ? "1" : CollisionGapTextBox.Text.Trim();
                config[MinimumOffsetKey] = string.IsNullOrWhiteSpace(MinimumOffsetTextBox.Text) ? "300" : MinimumOffsetTextBox.Text.Trim();
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private static bool TryGetBool(Dictionary<string, object> config, string key, out bool value)
        {
            value = false;
            if (!config.TryGetValue(key, out var raw) || raw == null)
            {
                return false;
            }

            if (raw is bool boolValue)
            {
                value = boolValue;
                return true;
            }

            if (raw is JToken token && token.Type == JTokenType.Boolean)
            {
                value = token.Value<bool>();
                return true;
            }

            if (raw is string text && bool.TryParse(text, out var parsed))
            {
                value = parsed;
                return true;
            }

            return false;
        }

        private static bool TryGetLong(Dictionary<string, object> config, string key, out long value)
        {
            value = 0;
            if (!config.TryGetValue(key, out var raw) || raw == null)
            {
                return false;
            }

            switch (raw)
            {
                case long longValue:
                    value = longValue;
                    return true;
                case int intValue:
                    value = intValue;
                    return true;
                case double doubleValue:
                    value = (long)doubleValue;
                    return true;
                case float floatValue:
                    value = (long)floatValue;
                    return true;
                case decimal decimalValue:
                    value = (long)decimalValue;
                    return true;
                case JToken token when token.Type == JTokenType.Integer:
                    value = token.Value<long>();
                    return true;
                case string text when long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed):
                    value = parsed;
                    return true;
            }

            return false;
        }

        private static bool TryGetString(Dictionary<string, object> config, string key, out string value)
        {
            value = null;
            if (!config.TryGetValue(key, out var raw) || raw == null)
            {
                return false;
            }

            if (raw is string text)
            {
                value = text;
                return true;
            }

            if (raw is JToken token && token.Type == JTokenType.String)
            {
                value = token.Value<string>();
                return true;
            }

            value = raw.ToString();
            return true;
        }

        private static bool TryGetDouble(Dictionary<string, object> config, string key, out double value)
        {
            value = 0;
            if (!config.TryGetValue(key, out var raw) || raw == null)
            {
                return false;
            }

            switch (raw)
            {
                case double doubleValue:
                    value = doubleValue;
                    return true;
                case float floatValue:
                    value = floatValue;
                    return true;
                case decimal decimalValue:
                    value = (double)decimalValue;
                    return true;
                case long longValue:
                    value = longValue;
                    return true;
                case int intValue:
                    value = intValue;
                    return true;
                case JToken token when token.Type == JTokenType.Float || token.Type == JTokenType.Integer:
                    value = token.Value<double>();
                    return true;
                case string text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed):
                    value = parsed;
                    return true;
            }

            return false;
        }

        private void RetagExecutionMode_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingRetagMode)
            {
                return;
            }

            _isUpdatingRetagMode = true;

            var checkbox = sender as CheckBox;
            if (checkbox == null || checkbox.IsChecked != true)
            {
                _isUpdatingRetagMode = false;
                return;
            }

            if (checkbox == RetagFullyAutomaticCheckBox)
            {
                if (RetagUserConfirmationCheckBox != null)
                {
                    RetagUserConfirmationCheckBox.IsChecked = false;
                }
            }
            else if (checkbox == RetagUserConfirmationCheckBox)
            {
                if (RetagFullyAutomaticCheckBox != null)
                {
                    RetagFullyAutomaticCheckBox.IsChecked = false;
                }
            }

            _isUpdatingRetagMode = false;
        }

        private void RetagSelectedButton_Click(object sender, RoutedEventArgs e)
        {
            ExecuteRetag(true);
        }

        private void NormalizeViewButton_Click(object sender, RoutedEventArgs e)
        {
            ExecuteRetag(false);
        }

        private void ExecuteRetag(bool useSelection)
        {
            if (_uiApplication?.ActiveUIDocument == null)
            {
                ShowNotice("Open a document before retagging.");
                return;
            }

            if (!CheckTagOptionsCurrent()) return;

            if (!TryReadLayoutSettings(out var settings, out var error))
            {
                ShowNotice(error, NoticeKind.Warning);
                return;
            }

            // The list holds detail items then, which are not tag types
            if (IsTreatedAsDetailLine(CategoryComboBox?.SelectedItem as TagCategoryOption))
            {
                settings.TagTypeId = ElementId.InvalidElementId;
            }

            List<(ElementId LinkId, ElementId ElementId)> selected = null;
            if (useSelection)
            {
                selected = GetSelectedKeys(_uiApplication.ActiveUIDocument);
                if (selected.Count == 0)
                {
                    ShowNotice("Select tags or tagged elements in the active view to retag.");
                    return;
                }
            }

            var isFullyAutomatic = RetagFullyAutomaticCheckBox?.IsChecked == true;
            var handler = isFullyAutomatic ? (RetagHandlerBase)_retagApplyHandler : _retagConfirmationHandler;
            handler.SelectedKeys = selected;
            handler.AdjustmentService = new Services.TagAdjustmentService
            {
                Settings = settings,
                ApplyChosenTagType = useSelection
            };

            (isFullyAutomatic ? _retagApplyExternalEvent : _retagConfirmationExternalEvent).Raise();
        }

        private void ShowRetagResult(RetagResult result)
        {
            ShowStatusMessage(result.GetSummaryMessage(), result.NeedsAttention);
        }

        private void LoadRetagExecutionMode()
        {
            if (RetagFullyAutomaticCheckBox == null || RetagUserConfirmationCheckBox == null)
            {
                return;
            }

            var config = LoadConfig();
            bool isFullyAutomatic = true;

            if (TryGetBool(config, RetagExecutionModeKey, out var value))
            {
                isFullyAutomatic = value;
            }

            _isUpdatingRetagMode = true;
            RetagFullyAutomaticCheckBox.IsChecked = isFullyAutomatic;
            RetagUserConfirmationCheckBox.IsChecked = !isFullyAutomatic;
            _isUpdatingRetagMode = false;
        }

        private void SaveRetagExecutionMode()
        {
            if (RetagFullyAutomaticCheckBox == null)
            {
                return;
            }

            try
            {
                var config = LoadConfig();
                config[RetagExecutionModeKey] = RetagFullyAutomaticCheckBox.IsChecked == true;
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private void LoadDirectionKeyword()
        {
            if (DirectionKeywordTextBox == null)
            {
                return;
            }

            var config = LoadConfig();
            if (TryGetString(config, DirectionKeywordKey, out var keyword))
            {
                DirectionKeywordTextBox.Text = keyword;
            }
        }

        private void SaveDirectionKeyword()
        {
            if (DirectionKeywordTextBox == null)
            {
                return;
            }

            try
            {
                var config = LoadConfig();
                config[DirectionKeywordKey] = DirectionKeywordTextBox.Text ?? string.Empty;
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private void AutoApplyDirectionTagTypes()
        {
            if (_isRefreshingTagOptions || _uiApplication?.ActiveUIDocument?.Document == null)
            {
                return;
            }

            var categoryOption = CategoryComboBox?.SelectedItem as TagCategoryOption;
            if (categoryOption == null || categoryOption.TagCategoryId == ElementId.InvalidElementId)
            {
                return;
            }

            var keyword = DirectionKeywordTextBox?.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(keyword))
            {
                return;
            }

            try
            {
                var checkResult = Services.DirectionTagTypeResolver.CheckDirectionTagTypes(
                    _uiApplication.ActiveUIDocument.Document,
                    categoryOption.TagCategoryId,
                    keyword,
                    (TagTypeComboBox?.SelectedItem as TagTypeOption)?.TypeId);

                if (checkResult.Success)
                {
                    PopulateDirectionTagTypes(categoryOption.TagCategoryId, checkResult);
                }
            }
            catch (Exception)
            {
                // Silently fail - user can manually trigger direction check if needed
            }
        }

        private void DirectionKeywordTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            SaveDirectionKeyword();
        }

        private void ActiveSelectionToggle_Click(object sender, RoutedEventArgs e)
        {
            if (ActiveSelectionToggleButton == null)
            {
                return;
            }

            var categoryOption = CategoryComboBox?.SelectedItem as TagCategoryOption;
            if (!IsLearning && IsTreatedAsDetailLine(categoryOption))
            {
                if (_isDetailLineSelectionActive || _isActiveSelectionModeActive)
                {
                    _isDetailLineSelectionActive = false;
                    _isActiveSelectionModeActive = false;
                    _detailLineSelectionViewId = null;
                    ActiveSelectionToggleButton.Content = "Select";
                    return;
                }

                if (!CheckTagOptionsCurrent() || !ValidateDetailLineSettings()) return;
                SaveDetailLineSettings();
                _isDetailLineSelectionActive = true;
                _detailLineSelectionViewId = _uiApplication?.ActiveUIDocument?.Document?.ActiveView?.Id;
                ActiveSelectionToggleButton.Content = "Stop";
                var useWireFilter = IsWireCategory(categoryOption);
                System.Threading.Tasks.Task.Run(() => RunDetailLineSelectionLoop(useWireFilter));
                return;
            }

            if (_isActiveSelectionModeActive)
            {
                _isActiveSelectionModeActive = false;
                _activeSelectionViewId = null;
                ActiveSelectionToggleButton.Content = "Select";
                return;
            }

            if (IsLearning ? !CheckLearnedCurrent() : !CheckTagOptionsCurrent() || !ValidateTagSettings())
            {
                return;
            }

            _isActiveSelectionModeActive = true;
            _activeSelectionViewId = _uiApplication?.ActiveUIDocument?.Document?.ActiveView?.Id;
            ActiveSelectionToggleButton.Content = "Stop";

            System.Threading.Tasks.Task.Run(() =>
            {
                RunActiveSelectionLoop();
            });
        }

        private bool ValidateTagSettings()
        {
            if (_uiApplication?.ActiveUIDocument == null)
            {
                ShowNotice("Open a document before using Active Selection.");
                return false;
            }

            var uiDoc = _uiApplication.ActiveUIDocument;
            var doc = uiDoc.Document;

            var categoryOption = CategoryComboBox?.SelectedItem as TagCategoryOption;
            if (categoryOption == null)
            {
                ShowNotice("Select a category to tag.");
                return false;
            }

            if (categoryOption.ElementCategoryId == ElementId.InvalidElementId)
            {
                ShowNotice("No matching element category found for this tag.");
                return false;
            }

            var tagTypeOption = TagTypeComboBox?.SelectedItem as TagTypeOption;
            if (tagTypeOption == null)
            {
                ShowNotice("Select a tag type.");
                return false;
            }

            if (!TryReadLayoutSettings(out _, out var error))
            {
                ShowNotice(error, NoticeKind.Warning);
                return false;
            }

            return true;
        }

        private void RunActiveSelectionLoop()
        {
            while (_isActiveSelectionModeActive)
            {
                try
                {
                    TagCategoryOption categoryOption = null;
                    bool shouldContinue = true;

                    Dispatcher.Invoke(() =>
                    {
                        if (!_isActiveSelectionModeActive)
                        {
                            shouldContinue = false;
                            return;
                        }

                        var uiDoc = _uiApplication?.ActiveUIDocument;
                        if (uiDoc == null)
                        {
                            _isActiveSelectionModeActive = false;
                            UpdateActiveSelectionButton();
                            shouldContinue = false;
                            return;
                        }

                        var doc = uiDoc.Document;
                        var view = doc.ActiveView;
                        if (view == null)
                        {
                            _isActiveSelectionModeActive = false;
                            UpdateActiveSelectionButton();
                            shouldContinue = false;
                            return;
                        }

                        // Projects from one template share view ids, so the project is checked too
                        if ((_activeSelectionViewId != null && view.Id != _activeSelectionViewId) || !IsTagOptionsDocument(doc))
                        {
                            _isActiveSelectionModeActive = false;
                            UpdateActiveSelectionButton();
                            shouldContinue = false;
                            return;
                        }

                        if (IsLearning)
                        {
                            shouldContinue = PickAndTagLearned(uiDoc);
                            return;
                        }

                        categoryOption = CategoryComboBox?.SelectedItem as TagCategoryOption;
                        if (categoryOption == null || categoryOption.ElementCategoryId == ElementId.InvalidElementId)
                        {
                            _isActiveSelectionModeActive = false;
                            UpdateActiveSelectionButton();
                            shouldContinue = false;
                            return;
                        }

                        Reference reference;
                        try
                        {
                            // PointOnElement is the only pick that reaches both the host model and the links
                            var includeLinks = IncludeLinksCheckBox?.IsChecked == true;
                            reference = uiDoc.Selection.PickObject(
                                includeLinks
                                    ? Autodesk.Revit.UI.Selection.ObjectType.PointOnElement
                                    : Autodesk.Revit.UI.Selection.ObjectType.Element,
                                new Services.CategorySelectionFilter(categoryOption.ElementCategoryId, includeLinks ? doc : null),
                                "Click an element to tag (ESC twice to exit)");
                        }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                        {
                            _isActiveSelectionModeActive = false;
                            UpdateActiveSelectionButton();
                            shouldContinue = false;
                            return;
                        }
                        catch
                        {
                            _isActiveSelectionModeActive = false;
                            UpdateActiveSelectionButton();
                            shouldContinue = false;
                            return;
                        }

                        // The settings can be changed between clicks
                        if (!TryReadLayoutSettings(out var settings, out var error))
                        {
                            ShowStatusMessage(error, true);
                            shouldContinue = false;
                            return;
                        }

                        _activeSelectionHandler.ElementToTag = Services.TagTarget.GetKey(reference);
                        _activeSelectionHandler.Settings = settings;
                        _activeSelectionHandler.SkipIfAlreadyTagged = SkipIfTaggedCheckBox?.IsChecked == true;
                        _activeSelectionExternalEvent.Raise();
                    });

                    if (!shouldContinue)
                    {
                        continue;
                    }

                    System.Threading.Thread.Sleep(300);

                    while (_activeSelectionExternalEvent.IsPending || _learnedPlacementExternalEvent.IsPending)
                    {
                        System.Threading.Thread.Sleep(50);
                    }
                }
                catch
                {
                    Dispatcher.Invoke(() =>
                    {
                        _isActiveSelectionModeActive = false;
                        UpdateActiveSelectionButton();
                    });
                    break;
                }
            }
        }

        private void UpdateActiveSelectionButton()
        {
            if (ActiveSelectionToggleButton != null)
            {
                ActiveSelectionToggleButton.Content = "Select";
            }
        }

        private void DirectionCheckButton_Click(object sender, RoutedEventArgs e)
        {
            if (_uiApplication?.ActiveUIDocument == null)
            {
                ShowNotice("Open a document before checking direction tag types.");
                return;
            }

            if (!CheckTagOptionsCurrent()) return;

            var doc = _uiApplication.ActiveUIDocument.Document;
            var categoryOption = CategoryComboBox?.SelectedItem as TagCategoryOption;
            if (categoryOption == null || categoryOption.TagCategoryId == ElementId.InvalidElementId)
            {
                ShowNotice("Select a tag category first.");
                return;
            }

            var keyword = DirectionKeywordTextBox?.Text ?? string.Empty;

            var checkResult = Services.DirectionTagTypeResolver.CheckDirectionTagTypes(
                doc,
                categoryOption.TagCategoryId,
                keyword,
                (TagTypeComboBox?.SelectedItem as TagTypeOption)?.TypeId);

            if (!checkResult.Success)
            {
                ShowNotice(checkResult.ErrorMessage, NoticeKind.Warning);
                return;
            }

            PopulateDirectionTagTypes(categoryOption.TagCategoryId, checkResult);

            ShowNotice(checkResult.GetSummary(), NoticeKind.Info, "Direction check");
        }

        private void FillDirectionTagTypeLists(ElementId tagCategoryId)
        {
            LeftTagTypes.Clear();
            RightTagTypes.Clear();
            UpTagTypes.Clear();
            DownTagTypes.Clear();

            if (!_tagTypesByCategory.TryGetValue(tagCategoryId, out var allTagTypes))
            {
                return;
            }

            foreach (var tagType in allTagTypes)
            {
                LeftTagTypes.Add(tagType);
                RightTagTypes.Add(tagType);
                UpTagTypes.Add(tagType);
                DownTagTypes.Add(tagType);
            }
        }

        private void PopulateDirectionTagTypes(ElementId tagCategoryId, Services.DirectionCheckResult checkResult)
        {
            FillDirectionTagTypeLists(tagCategoryId);

            if (checkResult.LeftMatch != null && checkResult.LeftMatch.Found)
            {
                var match = LeftTagTypes.FirstOrDefault(t => t.TypeId == checkResult.LeftMatch.TypeId);
                if (match != null)
                {
                    LeftTagTypeComboBox.SelectedItem = match;
                }
            }

            if (checkResult.RightMatch != null && checkResult.RightMatch.Found)
            {
                var match = RightTagTypes.FirstOrDefault(t => t.TypeId == checkResult.RightMatch.TypeId);
                if (match != null)
                {
                    RightTagTypeComboBox.SelectedItem = match;
                }
            }

            if (checkResult.UpMatch != null && checkResult.UpMatch.Found)
            {
                var match = UpTagTypes.FirstOrDefault(t => t.TypeId == checkResult.UpMatch.TypeId);
                if (match != null)
                {
                    UpTagTypeComboBox.SelectedItem = match;
                }
            }

            if (checkResult.DownMatch != null && checkResult.DownMatch.Found)
            {
                var match = DownTagTypes.FirstOrDefault(t => t.TypeId == checkResult.DownMatch.TypeId);
                if (match != null)
                {
                    DownTagTypeComboBox.SelectedItem = match;
                }
            }
        }

        private Services.DirectionTagTypeResolver GetDirectionResolver()
        {
            var resolver = new Services.DirectionTagTypeResolver();

            resolver.DirectionKeyword = DirectionKeywordTextBox?.Text ?? string.Empty;

            var leftOption = LeftTagTypeComboBox?.SelectedItem as TagTypeOption;
            resolver.LeftTagTypeId = leftOption?.TypeId ?? ElementId.InvalidElementId;

            var rightOption = RightTagTypeComboBox?.SelectedItem as TagTypeOption;
            resolver.RightTagTypeId = rightOption?.TypeId ?? ElementId.InvalidElementId;

            var upOption = UpTagTypeComboBox?.SelectedItem as TagTypeOption;
            resolver.UpTagTypeId = upOption?.TypeId ?? ElementId.InvalidElementId;

            var downOption = DownTagTypeComboBox?.SelectedItem as TagTypeOption;
            resolver.DownTagTypeId = downOption?.TypeId ?? ElementId.InvalidElementId;

            var defaultOption = TagTypeComboBox?.SelectedItem as TagTypeOption;
            resolver.DefaultTagTypeId = defaultOption?.TypeId ?? ElementId.InvalidElementId;

            return resolver;
        }

        public sealed class TagCategoryOption
        {
            public TagCategoryOption(ElementId tagCategoryId, ElementId elementCategoryId, string displayName, string tagCategoryName)
            {
                TagCategoryId = tagCategoryId;
                ElementCategoryId = elementCategoryId;
                DisplayName = displayName;
                TagCategoryName = tagCategoryName;
            }

            public ElementId TagCategoryId { get; }
            public ElementId ElementCategoryId { get; }
            public string DisplayName { get; }
            public string TagCategoryName { get; }

            public override string ToString() => DisplayName;
        }

        public sealed class TagTypeOption
        {
            public TagTypeOption(ElementId typeId, string familyName, string typeName)
            {
                TypeId = typeId;
                FamilyName = familyName;
                TypeName = typeName;
            }

            public ElementId TypeId { get; }
            public string FamilyName { get; }
            public string TypeName { get; }
            public string DisplayName => string.IsNullOrWhiteSpace(FamilyName)
                ? TypeName
                : $"{FamilyName} : {TypeName}";

            public override string ToString() => DisplayName;
        }

        public sealed class OrientationOption
        {
            public OrientationOption(string name, TagOrientation orientation)
            {
                Name = name;
                Orientation = orientation;
            }

            public string Name { get; }
            public TagOrientation Orientation { get; }

            public override string ToString() => Name;
        }

        public sealed class LeaderTypeOption
        {
            public LeaderTypeOption(string name, bool isAttachedEnd)
            {
                Name = name;
                IsAttachedEnd = isAttachedEnd;
            }

            public string Name { get; }
            public bool IsAttachedEnd { get; }

            public override string ToString() => Name;
        }

        private void LoadWindowPosition()
        {
            try
            {
                var config = LoadConfig();
                
                if (TryGetDouble(config, WindowLeftKey, out var left) && 
                    TryGetDouble(config, WindowTopKey, out var top))
                {
                    // Validate position is within screen bounds
                    var screenWidth = SystemParameters.VirtualScreenWidth;
                    var screenHeight = SystemParameters.VirtualScreenHeight;
                    
                    if (left >= 0 && left < screenWidth - 100 && 
                        top >= 0 && top < screenHeight - 100)
                    {
                        WindowStartupLocation = WindowStartupLocation.Manual;
                        Left = left;
                        Top = top;
                    }
                }
            }
            catch (Exception)
            {
                // If loading fails, keep default CenterScreen
            }
        }

        private void SaveWindowPosition()
        {
            try
            {
                var config = LoadConfig();
                config[WindowLeftKey] = Left;
                config[WindowTopKey] = Top;
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private void LoadPresets()
        {
            try
            {
                var config = LoadConfig();
                
                if (config.ContainsKey("Presets"))
                {
                    var presets = config["Presets"] as JObject;
                    if (presets != null)
                    {
                        foreach (var preset in presets.Properties())
                        {
                            Presets.Add(preset.Name);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // If loading fails, keep empty presets list
            }
        }

        private void LoadSelectedPreset()
        {
            try
            {
                var config = LoadConfig();
                
                if (TryGetString(config, SelectedPresetKey, out var selectedPreset))
                {
                    if (Presets.Contains(selectedPreset))
                    {
                        // Show which preset the settings came from, but keep the last session's values (restored
                        // separately): re-applying the preset would undo changes made after it was picked.
                        _showPresetWithoutApplying = true;
                        PresetComboBox.SelectedItem = selectedPreset;
                        _showPresetWithoutApplying = false;
                    }
                }
            }
            catch (Exception)
            {
                // If loading fails, no preset selected
            }
        }

        private void SaveSelectedPreset(string presetName)
        {
            try
            {
                var config = LoadConfig();
                config[SelectedPresetKey] = presetName;
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private void AddPresetButton_Click(object sender, RoutedEventArgs e)
        {
            ShowSheet("Save preset", "Saves the current settings under a name you can pick from the Preset list.",
                NoticeKind.Info, "Save", "Cancel", "Preset name", (save, name) =>
                {
                    if (!save || string.IsNullOrEmpty(name))
                    {
                        return;
                    }

                    if (Presets.Contains(name))
                    {
                        ShowSheet("Replace preset?", $"A preset named '{name}' already exists. Replace it with the current settings?",
                            NoticeKind.Warning, "Replace", "Cancel", null, (replace, _) =>
                            {
                                if (replace)
                                {
                                    SavePreset(name);
                                }
                            });
                        return;
                    }

                    SavePreset(name);
                });
        }

        private const string PresetFileFilter = "SmartTags preset (*.json)|*.json|All files (*.*)|*.*";
        private const string PresetFileFormat = "SmartTagsPreset";

        private void DeletePresetButton_Click(object sender, RoutedEventArgs e)
        {
            var presetName = PresetComboBox?.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(presetName))
            {
                return;
            }

            ShowSheet("Delete preset?", $"'{presetName}' is removed from the Preset list. The current settings stay as they are.",
                NoticeKind.Warning, "Delete", "Cancel", null, (delete, _) =>
                {
                    if (delete)
                    {
                        DeletePreset(presetName);
                    }
                });
        }

        private void DeletePreset(string presetName)
        {
            try
            {
                var config = LoadConfig();
                if (config.TryGetValue("Presets", out var value) && value is JObject presets)
                {
                    presets.Remove(presetName);
                    config["Presets"] = presets;
                }

                if (TryGetString(config, SelectedPresetKey, out var selectedPreset) && selectedPreset == presetName)
                {
                    config.Remove(SelectedPresetKey);
                }

                SaveConfig(config);
                Presets.Remove(presetName);
                ShowStatusMessage($"Preset '{presetName}' deleted.");
            }
            catch (Exception ex)
            {
                ShowNotice($"Failed to delete preset: {ex.Message}", NoticeKind.Error);
            }
        }

        private void ExportPresetButton_Click(object sender, RoutedEventArgs e)
        {
            var presetName = PresetComboBox?.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(presetName))
            {
                return;
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export preset",
                Filter = PresetFileFilter,
                DefaultExt = ".json",
                FileName = ToSafeFileName(presetName)
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            try
            {
                var config = LoadConfig();
                var presets = GetStoredPresets(config);
                var settings = presets?[presetName] as JObject;
                if (settings == null)
                {
                    ShowNotice($"Preset '{presetName}' was not found in the settings file.", NoticeKind.Warning);
                    return;
                }

                var file = new JObject
                {
                    ["Format"] = PresetFileFormat,
                    ["Version"] = 1,
                    ["Name"] = presetName,
                    ["Settings"] = settings
                };
                File.WriteAllText(dialog.FileName, file.ToString(Formatting.Indented));
                ShowStatusMessage($"Preset '{presetName}' exported.");
            }
            catch (Exception ex)
            {
                ShowNotice($"Failed to export preset: {ex.Message}", NoticeKind.Error);
            }
        }

        private void LoadPresetButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Load preset",
                Filter = PresetFileFilter,
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            string presetName;
            JObject settings;
            try
            {
                var file = JObject.Parse(File.ReadAllText(dialog.FileName));
                if ((string)file["Format"] == PresetFileFormat)
                {
                    presetName = (string)file["Name"];
                    settings = file["Settings"] as JObject;
                }
                else
                {
                    // A bare settings object (e.g. copied out of config.json): name it after the file.
                    presetName = null;
                    settings = file;
                }

                if (string.IsNullOrWhiteSpace(presetName))
                {
                    presetName = Path.GetFileNameWithoutExtension(dialog.FileName);
                }
            }
            catch (Exception ex)
            {
                ShowNotice($"The file could not be read as a preset: {ex.Message}", NoticeKind.Error);
                return;
            }

            if (settings == null || !settings.HasValues)
            {
                ShowNotice("The file does not contain any preset settings.", NoticeKind.Warning);
                return;
            }

            presetName = presetName.Trim();
            if (Presets.Contains(presetName))
            {
                ShowSheet("Replace preset?", $"A preset named '{presetName}' already exists. Replace it with the one from the file?",
                    NoticeKind.Warning, "Replace", "Cancel", null, (replace, _) =>
                    {
                        if (replace)
                        {
                            ImportPreset(presetName, settings);
                        }
                    });
                return;
            }

            ImportPreset(presetName, settings);
        }

        private void ImportPreset(string presetName, JObject settings)
        {
            try
            {
                var config = LoadConfig();
                var presets = GetStoredPresets(config);
                presets = presets ?? new JObject();
                presets[presetName] = settings;
                config["Presets"] = presets;
                SaveConfig(config);

                if (!Presets.Contains(presetName))
                {
                    Presets.Add(presetName);
                }

                // Selecting it applies the settings (and reloads them when an existing preset was replaced).
                if (Equals(PresetComboBox.SelectedItem, presetName))
                {
                    LoadPreset(presetName);
                }
                else
                {
                    PresetComboBox.SelectedItem = presetName;
                }

                ShowStatusMessage($"Preset '{presetName}' loaded.");
            }
            catch (Exception ex)
            {
                ShowNotice($"Failed to load preset: {ex.Message}", NoticeKind.Error);
            }
        }

        private void SelectByName(System.Windows.Controls.ComboBox comboBox, IEnumerable<TagTypeOption> options, Dictionary<string, object> presetDict, string key)
        {
            if (!TryGetString(presetDict, key, out var name) || string.IsNullOrEmpty(name))
            {
                return;
            }

            SelectByName(comboBox, options, name);
        }

        private static string ToSafeFileName(string name)
        {
            foreach (var invalid in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(invalid, '_');
            }

            return name;
        }

        private void PresetComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_showPresetWithoutApplying)
            {
                return;
            }

            var presetName = PresetComboBox?.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(presetName))
            {
                return;
            }

            // Switching away from a preset whose settings were changed would lose those changes: ask first.
            var previousPreset = e.RemovedItems.Count > 0 ? e.RemovedItems[0] as string : null;
            if (!string.IsNullOrEmpty(previousPreset) && previousPreset != presetName && HasUnsavedChanges(previousPreset))
            {
                ShowSheet($"Save changes to '{previousPreset}'?",
                    $"The current settings differ from the preset '{previousPreset}'. Loading '{presetName}' replaces them.",
                    NoticeKind.Warning, "Save", "Cancel", null,
                    (save, _) =>
                    {
                        if (save)
                        {
                            SavePreset(previousPreset, false);
                            ApplyPreset(presetName);
                        }
                        else
                        {
                            // Cancel: stay on the previous preset and keep the settings as they are
                            _showPresetWithoutApplying = true;
                            PresetComboBox.SelectedItem = previousPreset;
                            _showPresetWithoutApplying = false;
                        }
                    },
                    "Don't save", () => ApplyPreset(presetName));
                return;
            }

            ApplyPreset(presetName);
        }

        private void ApplyPreset(string presetName)
        {
            LoadPreset(presetName);
            SaveSelectedPreset(presetName);
        }

        private static JObject GetStoredPresets(Dictionary<string, object> config)
        {
            return config.TryGetValue("Presets", out var value) ? value as JObject : null;
        }

        /// <summary>
        /// True when the settings on screen differ from the stored preset. Only the values the preset stores are
        /// compared, so presets saved by an older version (fewer values) do not always count as changed. Type ids differ
        /// between projects; the type names are compared instead.
        /// </summary>
        private bool HasUnsavedChanges(string presetName)
        {
            try
            {
                var stored = GetStoredPresets(LoadConfig())?[presetName] as JObject;
                if (stored == null)
                {
                    return false;
                }

                var current = BuildPresetSettings();
                return stored.Properties()
                    .Where(property => !property.Name.EndsWith("TagTypeId", StringComparison.Ordinal))
                    .Where(property => !IsMissingTagType(property))
                    .Any(property => !JToken.DeepEquals(property.Value, current[property.Name]));
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// True when the stored value names a tag type the open project does not have and the user did not pick another one.
        /// That is not a change by the user, and saving it would overwrite the preset.
        /// </summary>
        private bool IsMissingTagType(JProperty property)
        {
            var isMainType = property.Name == "TagTypeName" || property.Name == "DetailLineItemTypeName";
            if (!isMainType && !property.Name.EndsWith("TagTypeName", StringComparison.Ordinal))
            {
                return false;
            }

            var name = property.Value.ToString();
            if (name.Length == 0 || TagTypes.Concat(_tagTypesByCategory.Values.SelectMany(types => types)).Any(type => type.DisplayName == name))
            {
                return false;
            }

            // The window itself leaves the main type empty, or selects the first one when it opens
            return !isMainType || TagTypeComboBox.SelectedItem == null || Equals(TagTypeComboBox.SelectedItem, TagTypes.FirstOrDefault());
        }

        /// <summary>A preset from another project can name a tag type this one does not have. The user has to pick one then.</summary>
        private void ClearMissingPresetTagType(string tagTypeName)
        {
            if (TagTypes.Any(type => type.DisplayName == tagTypeName))
            {
                return;
            }

            TagTypeComboBox.SelectedIndex = -1;
            ShowNotice($"The preset's tag type \"{tagTypeName}\" is not in this project. Choose a tag type from the list.", NoticeKind.Warning);
        }

        private void LoadPreset(string presetName)
        {
            try
            {
                var config = LoadConfig();
                
                if (!config.ContainsKey("Presets"))
                {
                    return;
                }
                
                var presets = config["Presets"] as JObject;
                if (presets == null || !presets.ContainsKey(presetName))
                {
                    return;
                }
                
                var preset = presets[presetName] as JObject;
                if (preset == null)
                {
                    return;
                }
                
                _isLoadingPreset = true;
                var presetDict = preset.ToObject<Dictionary<string, object>>();

                // Direction Keyword - before the category, whose change matches the direction tag types by keyword
                if (TryGetString(presetDict, "DirectionKeyword", out var keyword))
                {
                    DirectionKeywordTextBox.Text = keyword;
                }

                // Tag Selection - match by name since IDs are document-specific
                if (TryGetString(presetDict, "CategoryName", out var categoryName))
                {
                    var matchingCategory = TagCategories.FirstOrDefault(c => c.DisplayName == categoryName);
                    if (matchingCategory != null)
                    {
                        if (CategoryComboBox.SelectedItem == matchingCategory)
                        {
                            // Same category: no selection change, so match the direction tag types for the new keyword here
                            AutoApplyDirectionTagTypes();
                        }
                        else
                        {
                            CategoryComboBox.SelectedItem = matchingCategory;
                        }

                        // The category change resets this; restore it before the tag type (it changes the type list)
                        if (TryGetBool(presetDict, "TreatWireAsDetailLine", out var treatWire) && TreatWireAsDetailLineCheckBox.Visibility == System.Windows.Visibility.Visible)
                        {
                            TreatWireAsDetailLineCheckBox.IsChecked = treatWire;
                        }

                        // Wait for category selection to populate TagTypes before setting tag type
                        TryGetString(presetDict, "TagTypeName", out var tagTypeName);
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!string.IsNullOrEmpty(tagTypeName))
                            {
                                // Use SelectedIndex for more reliable selection
                                for (int i = 0; i < TagTypes.Count; i++)
                                {
                                    if (TagTypes[i].DisplayName == tagTypeName)
                                    {
                                        TagTypeComboBox.SelectedIndex = i;
                                        TagTypeComboBox.UpdateLayout();
                                        break;
                                    }
                                }

                                ClearMissingPresetTagType(tagTypeName);
                            }

                            // Direction tag types chosen by hand override the keyword match
                            SelectByName(LeftTagTypeComboBox, LeftTagTypes, presetDict, "LeftTagTypeName");
                            SelectByName(RightTagTypeComboBox, RightTagTypes, presetDict, "RightTagTypeName");
                            SelectByName(UpTagTypeComboBox, UpTagTypes, presetDict, "UpTagTypeName");
                            SelectByName(DownTagTypeComboBox, DownTagTypes, presetDict, "DownTagTypeName");
                        }), System.Windows.Threading.DispatcherPriority.Background);
                    }
                }

                // Placement Options

                if (TryGetBool(presetDict, "HasLeader", out var hasLeader))
                {
                    LeaderLineCheckBox.IsChecked = hasLeader;
                }
                
                if (TryGetString(presetDict, "LeaderLength", out var leaderLength))
                {
                    LeaderLengthTextBox.Text = leaderLength;
                }
                
                if (TryGetString(presetDict, "LeaderType", out var leaderType))
                {
                    var matchingLeaderType = LeaderTypes.FirstOrDefault(lt => lt.Name == leaderType);
                    if (matchingLeaderType != null)
                    {
                        LeaderTypeComboBox.SelectedItem = matchingLeaderType;
                    }
                }
                
                if (TryGetString(presetDict, "Orientation", out var orientation))
                {
                    var matchingOrientation = OrientationOptions.FirstOrDefault(o => o.Name == orientation);
                    if (matchingOrientation != null)
                    {
                        OrientationComboBox.SelectedItem = matchingOrientation;
                    }
                }
                
                if (TryGetString(presetDict, "Angle", out var angle))
                {
                    AngleTextBox.Text = angle;
                }
                
                if (TryGetBool(presetDict, "DetectElementRotation", out var detectRotation))
                {
                    DetectRotationCheckBox.IsChecked = detectRotation;
                }
                
                // Placement Direction
                if (TryGetString(presetDict, "PlacementDirection", out var direction))
                {
                    if (Enum.TryParse<PlacementDirection>(direction, true, out var parsedDirection))
                    {
                        SetPlacementDirection(parsedDirection);
                    }
                }
                
                // Anchor Point
                if (TryGetString(presetDict, "AnchorPoint", out var anchorPoint))
                {
                    if (Enum.TryParse<Services.AnchorPoint>(anchorPoint, true, out var parsedAnchor))
                    {
                        SetAnchorPoint(parsedAnchor);
                    }
                }
                
                // Collision Detection
                if (TryGetBool(presetDict, "EnableCollisionDetection", out var enableCollision))
                {
                    CollisionDetectionCheckBox.IsChecked = enableCollision;
                }
                
                if (TryGetString(presetDict, "CollisionGap", out var collisionGap))
                {
                    CollisionGapTextBox.Text = collisionGap;
                }
                
                if (TryGetString(presetDict, "MinimumOffset", out var minimumOffset))
                {
                    MinimumOffsetTextBox.Text = minimumOffset;
                }
                
                // Retag/Normalize
                if (TryGetBool(presetDict, "RetagFullyAutomatic", out var fullyAutomatic))
                {
                    _isUpdatingRetagMode = true;
                    RetagFullyAutomaticCheckBox.IsChecked = fullyAutomatic;
                    RetagUserConfirmationCheckBox.IsChecked = !fullyAutomatic;
                    _isUpdatingRetagMode = false;
                }
                
                // Active Selection
                if (TryGetBool(presetDict, "SkipIfTagged", out var skipIfTagged))
                {
                    SkipIfTaggedCheckBox.IsChecked = skipIfTagged;
                }

                if (TryGetBool(presetDict, "IncludeLinks", out var includeLinks))
                {
                    IncludeLinksCheckBox.IsChecked = includeLinks;
                }

                // Detail Line Annotation
                if (TryGetString(presetDict, "DetailLineItemTypeName", out var detailLineItemTypeName))
                {
                    var matchingDetailType = TagTypes.FirstOrDefault(t => t.DisplayName == detailLineItemTypeName);
                    if (matchingDetailType != null)
                    {
                        TagTypeComboBox.SelectedItem = matchingDetailType;
                    }
                }

                if (TryGetString(presetDict, "DetailLineOffset", out var detailLineOffset))
                {
                    if (DetailLineOffsetTextBox != null)
                    {
                        DetailLineOffsetTextBox.Text = detailLineOffset;
                    }
                }

                if (TryGetString(presetDict, "DetailLineDirection", out var detailLineDir))
                {
                    if (Enum.TryParse<PlacementDirection>(detailLineDir, true, out var parsedDetailDir))
                    {
                        SetDetailLineDirection(parsedDetailDir);
                    }
                }

                if (TryGetBool(presetDict, "DetailLineAlignToLine", out var detailLineAlign))
                {
                    if (DetailLineAlignToLineCheckBox != null)
                    {
                        DetailLineAlignToLineCheckBox.IsChecked = detailLineAlign;
                    }
                }
            }
            catch (Exception ex)
            {
                ShowNotice($"Failed to load preset: {ex.Message}", NoticeKind.Error);
            }
            finally
            {
                // Always reset the loading flags, even if there was an error
                _isLoadingPreset = false;
                _isInitializing = false;
            }
        }

        private void LoadDetailLineSettings()
        {
            if (DetailLineOffsetTextBox == null)
            {
                return;
            }

            var config = LoadConfig();

            if (TryGetString(config, DetailLineOffsetKey, out var offset))
            {
                DetailLineOffsetTextBox.Text = string.IsNullOrWhiteSpace(offset) ? "0" : offset;
            }
            else
            {
                DetailLineOffsetTextBox.Text = "0";
            }

            if (TryGetString(config, DetailLineDirectionKey, out var dir))
            {
                if (Enum.TryParse<PlacementDirection>(dir, true, out var parsedDir))
                {
                    SetDetailLineDirection(parsedDir);
                }
            }

            if (TryGetBool(config, DetailLineAlignKey, out var align))
            {
                if (DetailLineAlignToLineCheckBox != null)
                {
                    DetailLineAlignToLineCheckBox.IsChecked = align;
                }
            }
        }

        private void SaveDetailLineSettings()
        {
            if (DetailLineOffsetTextBox == null)
            {
                return;
            }

            try
            {
                var config = LoadConfig();
                config[DetailLineOffsetKey] = DetailLineOffsetTextBox.Text ?? "0";
                config[DetailLineDirectionKey] = GetDetailLineDirection().ToString();
                config[DetailLineAlignKey] = DetailLineAlignToLineCheckBox?.IsChecked == true;
                var detailItemTypeOption = TagTypeComboBox?.SelectedItem as TagTypeOption;
                config[DetailLineItemTypeNameKey] = detailItemTypeOption?.DisplayName ?? string.Empty;
                SaveConfig(config);
            }
            catch (Exception)
            {
            }
        }

        private PlacementDirection GetDetailLineDirection()
        {
            if (DetailLineOffsetUpRadio?.IsChecked == true) return PlacementDirection.Up;
            if (DetailLineOffsetDownRadio?.IsChecked == true) return PlacementDirection.Down;
            if (DetailLineOffsetLeftRadio?.IsChecked == true) return PlacementDirection.Left;
            return PlacementDirection.Right;
        }

        private void SetDetailLineDirection(PlacementDirection direction)
        {
            if (DetailLineOffsetUpRadio == null) return;
            DetailLineOffsetUpRadio.IsChecked = direction == PlacementDirection.Up;
            DetailLineOffsetDownRadio.IsChecked = direction == PlacementDirection.Down;
            DetailLineOffsetLeftRadio.IsChecked = direction == PlacementDirection.Left;
            DetailLineOffsetRightRadio.IsChecked = direction == PlacementDirection.Right;
        }

        private bool ValidateDetailLineSettings()
        {
            if (_uiApplication?.ActiveUIDocument == null)
            {
                ShowNotice("Open a document before annotating detail lines.");
                return false;
            }

            var detailTypeOption = TagTypeComboBox?.SelectedItem as TagTypeOption;
            if (detailTypeOption == null)
            {
                ShowNotice("Select a detail item type to place.");
                return false;
            }

            return true;
        }

        private void ConfigureDetailLineHandler(IList<ElementId> targetIds)
        {
            var detailTypeOption = TagTypeComboBox?.SelectedItem as TagTypeOption;
            if (detailTypeOption == null)
            {
                return;
            }

            _detailLineAnnotationHandler.DetailItemTypeId = detailTypeOption.TypeId;
            _detailLineAnnotationHandler.AlignToLineDirection = DetailLineAlignToLineCheckBox?.IsChecked == true;
            _detailLineAnnotationHandler.OffsetDirection = GetDetailLineDirection();
            _detailLineAnnotationHandler.UseWireElements = IsWireCategory(CategoryComboBox?.SelectedItem as TagCategoryOption)
                && TreatWireAsDetailLineCheckBox?.IsChecked == true;

            // Parse offset as plain millimeter number from the textbox
            double offsetMm = 0;
            var offsetText = DetailLineOffsetTextBox?.Text;
            if (!string.IsNullOrWhiteSpace(offsetText))
            {
                double.TryParse(offsetText, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out offsetMm);
            }

            _detailLineAnnotationHandler.OffsetMillimeters = offsetMm;

            if (targetIds != null)
            {
                _detailLineAnnotationHandler.UseSelection = true;
                _detailLineAnnotationHandler.TargetElementIds = targetIds;
            }
            else
            {
                _detailLineAnnotationHandler.UseSelection = false;
                _detailLineAnnotationHandler.TargetElementIds = null;
            }
        }

        private void RunDetailLineSelectionLoop(bool useWireFilter = false)
        {
            while (_isDetailLineSelectionActive)
            {
                try
                {
                    ElementId selectedElementId = null;
                    bool shouldContinue = true;

                    Dispatcher.Invoke(() =>
                    {
                        if (!_isDetailLineSelectionActive)
                        {
                            shouldContinue = false;
                            return;
                        }

                        var uiDoc = _uiApplication?.ActiveUIDocument;
                        if (uiDoc == null)
                        {
                            _isDetailLineSelectionActive = false;
                            UpdateActiveSelectionButton();
                            shouldContinue = false;
                            return;
                        }

                        var doc = uiDoc.Document;
                        var view = doc.ActiveView;
                        if (view == null)
                        {
                            _isDetailLineSelectionActive = false;
                            UpdateActiveSelectionButton();
                            shouldContinue = false;
                            return;
                        }

                        if ((_detailLineSelectionViewId != null && view.Id != _detailLineSelectionViewId) || !IsTagOptionsDocument(doc))
                        {
                            _isDetailLineSelectionActive = false;
                            UpdateActiveSelectionButton();
                            shouldContinue = false;
                            return;
                        }

                        try
                        {
                            var promptText = useWireFilter
                                ? "Click a wire to annotate (ESC to exit)"
                                : "Click a detail line to annotate (ESC to exit)";
                            Autodesk.Revit.UI.Selection.ISelectionFilter filter = useWireFilter
                                ? (Autodesk.Revit.UI.Selection.ISelectionFilter)new Services.WireSelectionFilter()
                                : new Services.DetailLineSelectionFilter();
                            var reference = uiDoc.Selection.PickObject(
                                Autodesk.Revit.UI.Selection.ObjectType.Element,
                                filter,
                                promptText);

                            if (reference != null)
                            {
                                selectedElementId = reference.ElementId;
                            }
                        }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                        {
                            _isDetailLineSelectionActive = false;
                            UpdateActiveSelectionButton();
                            shouldContinue = false;
                            return;
                        }
                        catch
                        {
                            _isDetailLineSelectionActive = false;
                            UpdateActiveSelectionButton();
                            shouldContinue = false;
                            return;
                        }

                        if (selectedElementId == null || selectedElementId == ElementId.InvalidElementId)
                        {
                            shouldContinue = false;
                            return;
                        }

                        ConfigureDetailLineHandler(new List<ElementId> { selectedElementId });
                        _detailLineAnnotationExternalEvent.Raise();
                    });

                    if (!shouldContinue)
                    {
                        continue;
                    }

                    System.Threading.Thread.Sleep(300);

                    while (_detailLineAnnotationExternalEvent.IsPending)
                    {
                        System.Threading.Thread.Sleep(50);
                    }
                }
                catch
                {
                    Dispatcher.Invoke(() =>
                    {
                        _isDetailLineSelectionActive = false;
                        UpdateActiveSelectionButton();
                    });
                    break;
                }
            }
        }

        /// <summary>The current settings as a preset (also used to detect unsaved changes to the shown preset).</summary>
        private JObject BuildPresetSettings()
        {
            var preset = new Dictionary<string, object>();
            
            // Tag Selection
            var categoryOption = CategoryComboBox?.SelectedItem as TagCategoryOption;
            if (categoryOption != null)
            {
                preset["CategoryId"] = GetElementIdValue(categoryOption.TagCategoryId);
                preset["CategoryName"] = categoryOption.DisplayName;
            }
            
            var tagTypeOption = TagTypeComboBox?.SelectedItem as TagTypeOption;
            if (tagTypeOption != null)
            {
                preset["TagTypeId"] = GetElementIdValue(tagTypeOption.TypeId);
                preset["TagTypeName"] = tagTypeOption.DisplayName;
            }

            if (TreatWireAsDetailLineCheckBox?.Visibility == System.Windows.Visibility.Visible)
            {
                preset["TreatWireAsDetailLine"] = TreatWireAsDetailLineCheckBox.IsChecked == true;
            }
            
            // Direction Tag Override
            preset["DirectionKeyword"] = DirectionKeywordTextBox?.Text ?? string.Empty;
            
            var leftTagType = LeftTagTypeComboBox?.SelectedItem as TagTypeOption;
            if (leftTagType != null)
            {
                preset["LeftTagTypeId"] = GetElementIdValue(leftTagType.TypeId);
                preset["LeftTagTypeName"] = leftTagType.DisplayName;
            }
            
            var rightTagType = RightTagTypeComboBox?.SelectedItem as TagTypeOption;
            if (rightTagType != null)
            {
                preset["RightTagTypeId"] = GetElementIdValue(rightTagType.TypeId);
                preset["RightTagTypeName"] = rightTagType.DisplayName;
            }
            
            var upTagType = UpTagTypeComboBox?.SelectedItem as TagTypeOption;
            if (upTagType != null)
            {
                preset["UpTagTypeId"] = GetElementIdValue(upTagType.TypeId);
                preset["UpTagTypeName"] = upTagType.DisplayName;
            }
            
            var downTagType = DownTagTypeComboBox?.SelectedItem as TagTypeOption;
            if (downTagType != null)
            {
                preset["DownTagTypeId"] = GetElementIdValue(downTagType.TypeId);
                preset["DownTagTypeName"] = downTagType.DisplayName;
            }
            
            // Placement Options
            preset["HasLeader"] = LeaderLineCheckBox?.IsChecked == true;
            preset["LeaderLength"] = LeaderLengthTextBox?.Text ?? "0";
            
            var leaderType = LeaderTypeComboBox?.SelectedItem as LeaderTypeOption;
            preset["LeaderType"] = leaderType?.Name ?? "Attached end";
            
            var orientation = OrientationComboBox?.SelectedItem as OrientationOption;
            preset["Orientation"] = orientation?.Name ?? "Horizontal";
            
            preset["Angle"] = AngleTextBox?.Text ?? "0";
            preset["DetectElementRotation"] = DetectRotationCheckBox?.IsChecked == true;
            
            // Placement Direction
            preset["PlacementDirection"] = GetPlacementDirection().ToString();
            
            // Anchor Point
            preset["AnchorPoint"] = GetAnchorPoint().ToString();
            
            // Collision Detection
            preset["EnableCollisionDetection"] = CollisionDetectionCheckBox?.IsChecked == true;
            preset["CollisionGap"] = CollisionGapTextBox?.Text ?? "1";
            preset["MinimumOffset"] = MinimumOffsetTextBox?.Text ?? "300";

            // Detail Line Annotation
            var detailItemTypeOption = TagTypeComboBox?.SelectedItem as TagTypeOption;
            preset["DetailLineItemTypeName"] = detailItemTypeOption?.DisplayName ?? string.Empty;
            preset["DetailLineOffset"] = DetailLineOffsetTextBox?.Text ?? "0";
            preset["DetailLineDirection"] = GetDetailLineDirection().ToString();
            preset["DetailLineAlignToLine"] = DetailLineAlignToLineCheckBox?.IsChecked == true;

            // Retag/Normalize
            preset["RetagFullyAutomatic"] = RetagFullyAutomaticCheckBox?.IsChecked == true;
            
            // Active Selection
            preset["SkipIfTagged"] = SkipIfTaggedCheckBox?.IsChecked == true;
            preset["IncludeLinks"] = IncludeLinksCheckBox?.IsChecked == true;
            
            return JObject.FromObject(preset);
        }

        /// <summary>Stores the current settings under <paramref name="presetName"/> (replacing a preset of that name).</summary>
        private void SavePreset(string presetName, bool selectAfterSave = true)
        {
            try
            {
                var config = LoadConfig();
                var presets = GetStoredPresets(config) ?? new JObject();
                presets[presetName] = BuildPresetSettings();
                config["Presets"] = presets;

                SaveConfig(config);

                // Add preset to combobox if not already there
                if (!Presets.Contains(presetName))
                {
                    Presets.Add(presetName);
                }

                if (selectAfterSave)
                {
                    // The settings on screen already are the preset: show it without applying it again
                    _showPresetWithoutApplying = true;
                    PresetComboBox.SelectedItem = presetName;
                    _showPresetWithoutApplying = false;
                    SaveSelectedPreset(presetName);
                }

                ShowStatusMessage($"Preset '{presetName}' saved.");
            }
            catch (Exception ex)
            {
                ShowNotice($"Failed to save preset: {ex.Message}", NoticeKind.Error);
            }
        }
    }
}
