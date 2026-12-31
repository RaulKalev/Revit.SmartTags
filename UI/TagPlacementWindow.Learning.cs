using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using SmartTags.ExternalEvents;
using SmartTags.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using Visibility = System.Windows.Visibility;

namespace SmartTags.UI
{
    /// <summary>"Learn from existing tags": the window shows what the project's tags teach instead of the settings.</summary>
    public partial class TagPlacementWindow
    {
        private const string LearnFromTagsKey = "TagPlacementWindow.LearnFromTags";
        private const double DefaultGapMillimeters = 1.0;
        private const int MaxNamesWithoutExample = 4;

        private readonly LearnedTagCache _learnedTags = new LearnedTagCache();
        private LearnedTagPlacementHandler _learnedPlacementHandler;
        private ExternalEvent _learnedPlacementExternalEvent;
        private ExternalEvent _learnTagsExternalEvent;

        // Ticks changed by hand, kept while the same view is worked on
        private readonly Dictionary<string, bool> _chosenTypes = new Dictionary<string, bool>();
        private LearnedTagModel _shownModel;

        public ObservableCollection<LearnedTypeOption> LearnedTypes { get; } = new ObservableCollection<LearnedTypeOption>();

        private bool IsLearning => LearnFromTagsSwitch?.IsChecked == true;

        private void InitializeLearning()
        {
            _learnTagsExternalEvent = ExternalEvent.Create(new LearnTagsHandler(_learnedTags)
            {
                OnLearned = ShowLearned,
                OnStatusMessage = ShowStatusMessage
            });
            _learnedPlacementHandler = new LearnedTagPlacementHandler(_learnedTags)
            {
                OnStatusMessage = ShowStatusMessage,
                OnTagged = RefreshLearned
            };
            _learnedPlacementExternalEvent = ExternalEvent.Create(_learnedPlacementHandler);

            LearnFromTagsSwitch.IsChecked = TryGetBool(LoadConfig(), LearnFromTagsKey, out var isLearning) && isLearning;
            UpdateLearningVisibility();
            Activated += (s, e) => RefreshLearned();
        }

        private void RefreshLearned()
        {
            if (IsLearning && !_isActiveSelectionModeActive)
            {
                _learnTagsExternalEvent.Raise();
            }
        }

        private void LearnFromTags_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing)
            {
                return;
            }

            if (_isActiveSelectionModeActive || _isDetailLineSelectionActive)
            {
                _isActiveSelectionModeActive = false;
                _isDetailLineSelectionActive = false;
                UpdateActiveSelectionButton();
            }

            UpdateLearningVisibility();
            RefreshLearned();
            try
            {
                var config = LoadConfig();
                config[LearnFromTagsKey] = IsLearning;
                SaveConfig(config);
            }
            catch (Exception)
            {
                // Only the choice for the next session is lost
            }
        }

        private void UpdateLearningVisibility()
        {
            var settings = IsLearning ? Visibility.Collapsed : Visibility.Visible;
            PresetRow.Visibility = settings;
            SettingsView.Visibility = settings;
            LearnedView.Visibility = IsLearning ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowLearned(LearnedTagOverview overview)
        {
            var model = overview == null ? null : _learnedTags.Model;
            if (model == null || !model.IsForSameView(_shownModel))
            {
                _chosenTypes.Clear();
            }

            _shownModel = model;
            LearnedTypes.Clear();
            foreach (var type in overview?.Types ?? Enumerable.Empty<LearnedTypeInfo>())
            {
                LearnedTypes.Add(new LearnedTypeOption(type, _chosenTypes));
            }

            LearnedTypesCard.Visibility = LearnedTypes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            LearnedEmptyText.Visibility = LearnedTypes.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            LearnedEmptyText.Text = overview == null
                ? "Open a view with elements to tag."
                : "Nothing in this view has an example yet. Tag one element of each kind by hand, the way you want it. The rest can then be tagged from here.";

            var withoutExample = overview?.TypesWithoutExample ?? new List<string>();
            LearnedMissingText.Visibility = LearnedTypes.Count > 0 && withoutExample.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            LearnedMissingText.Text = "No example yet: " + ListNames(withoutExample) + ". Tag one of each by hand and it appears in the list.";
            LearnedMissingText.ToolTip = string.Join("\n", withoutExample);
        }

        private static string ListNames(List<string> names)
        {
            return string.Join(", ", names.Take(MaxNamesWithoutExample)) +
                   (names.Count > MaxNamesWithoutExample ? $" and {names.Count - MaxNamesWithoutExample} more" : string.Empty);
        }

        /// <summary>
        /// False, with a notice, when the list belongs to another view. The learned tags are then read again.
        /// </summary>
        private bool CheckLearnedCurrent()
        {
            var doc = _uiApplication?.ActiveUIDocument?.Document;
            if (doc == null)
            {
                ShowNotice("Open a document before placing tags.");
                return false;
            }

            if (_shownModel != null && _shownModel.IsFor(doc, doc.ActiveView))
            {
                return true;
            }

            _learnTagsExternalEvent.Raise();
            ShowNotice("Another view is active now. The list was read again for it: check it and try again.");
            return false;
        }

        private void TagAllLearned()
        {
            if (!CheckLearnedCurrent())
            {
                return;
            }

            var chosen = LearnedTypes.Where(type => type.IsChosen).Select(type => type.TypeKey).ToList();
            if (chosen.Count == 0)
            {
                ShowNotice(LearnedTypes.Count > 0 ? "Tick at least one kind of element in the list." : LearnedEmptyText.Text);
                return;
            }

            _learnedPlacementHandler.TypeKeys = new HashSet<string>(chosen);
            RaiseLearnedPlacement(null, false);
        }

        private void TagSelectedLearned()
        {
            var uiDoc = _uiApplication?.ActiveUIDocument;
            var selected = uiDoc == null ? null : GetSelectedKeys(uiDoc);
            if (selected == null || selected.Count == 0)
            {
                ShowNotice("Select elements in the active view to tag.");
                return;
            }

            RaiseLearnedPlacement(selected, false);
        }

        private void RaiseLearnedPlacement(IList<(ElementId LinkId, ElementId ElementId)> targetKeys, bool isOneByOne)
        {
            _learnedPlacementHandler.TargetKeys = targetKeys;
            _learnedPlacementHandler.IsOneByOne = isOneByOne;
            _learnedPlacementHandler.SkipIfAlreadyTagged = SkipIfTaggedCheckBox?.IsChecked == true;
            _learnedPlacementHandler.GapMillimeters =
                TryParseCollisionGap(CollisionGapTextBox.Text, out var gap, out _) ? gap : DefaultGapMillimeters;
            _learnedPlacementExternalEvent.Raise();
        }

        /// <summary>
        /// One round of the Select mode: the user clicks an element that has examples, and it is tagged like them. False when
        /// the mode ended.
        /// </summary>
        private bool PickAndTagLearned(UIDocument uiDoc)
        {
            try
            {
                // PointOnElement is the only pick that reaches both the host model and the links
                var includeLinks = _shownModel.Categories.Any(category => category.IncludesLinks);
                var reference = uiDoc.Selection.PickObject(
                    includeLinks ? ObjectType.PointOnElement : ObjectType.Element,
                    new CategorySelectionFilter(_shownModel.CanTag, includeLinks ? uiDoc.Document : null),
                    "Click an element to tag like the others (ESC twice to exit)");
                RaiseLearnedPlacement(new[] { TagTarget.GetKey(reference) }, true);
                return true;
            }
            catch (Exception)
            {
                // Esc, or Revit cannot pick in this view
                _isActiveSelectionModeActive = false;
                UpdateActiveSelectionButton();
                RefreshLearned();
                return false;
            }
        }

        /// <summary>A line of the list: an element type in the view and how its elements are tagged.</summary>
        public sealed class LearnedTypeOption
        {
            private readonly Dictionary<string, bool> _chosenTypes;
            private bool _isChosen;

            public LearnedTypeOption(LearnedTypeInfo type, Dictionary<string, bool> chosenTypes)
            {
                _chosenTypes = chosenTypes;
                TypeKey = type.TypeKey;
                Name = type.Name;
                _isChosen = chosenTypes.TryGetValue(type.TypeKey, out var isChosen) ? isChosen : type.IsUsual;
                Summary = $"{type.UntaggedCount} of {type.ElementCount} without a tag  ·  {type.TagNames}";
                Details = GetDetails(type);
            }

            public string TypeKey { get; }
            public string Name { get; }
            public string Summary { get; }
            public string Details { get; }

            public bool IsChosen
            {
                get => _isChosen;
                set
                {
                    _isChosen = value;
                    _chosenTypes[TypeKey] = value;
                }
            }

            private static string GetDetails(LearnedTypeInfo type)
            {
                var lines = new List<string> { type.Name, $"Learned from {type.ExampleCount} tagged element(s)." };
                if (type.ExampleCount > 1)
                {
                    lines.Add($"{type.PredictedCount} of them have their tag where the others suggest it.");
                }

                if (type.DecidingParameter != null)
                {
                    lines.Add($"The place depends on '{type.DecidingParameter}'.");
                }

                if (!type.IsUsual)
                {
                    lines.Add("Not ticked, because views like this one do not have it tagged.");
                }

                return string.Join("\n", lines);
            }
        }
    }
}
