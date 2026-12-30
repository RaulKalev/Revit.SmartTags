using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SmartTags.Services;
using System;
using System.Collections.Generic;

namespace SmartTags.ExternalEvents
{
    /// <summary>
    /// What the automatic and the confirming retag have in common: find the tags, adjust them, report the result.
    /// </summary>
    public abstract class RetagHandlerBase : IExternalEventHandler
    {
        /// <summary>
        /// Selected tags and elements for Retag selected (see <see cref="TagTarget.Key"/>), or null to normalize the view.
        /// </summary>
        public ICollection<(ElementId LinkId, ElementId ElementId)> SelectedKeys { get; set; }
        public TagAdjustmentService AdjustmentService { get; set; }

        /// <summary>Receives the result when the run is finished, whatever happened.</summary>
        public Action<RetagResult> OnCompleted { get; set; }

        protected string OperationName => SelectedKeys != null ? "Retag Selected" : "Normalize View";

        public void Execute(UIApplication app)
        {
            var result = new RetagResult();
            try
            {
                Run(app.ActiveUIDocument, result);
            }
            catch (Exception ex)
            {
                result.ErrorMessage = $"Error: {ex.Message}";
            }

            OnCompleted?.Invoke(result);
        }

        private void Run(UIDocument uiDoc, RetagResult result)
        {
            var view = uiDoc?.Document.ActiveView;
            if (view == null || AdjustmentService == null)
            {
                result.ErrorMessage = "No active view.";
                return;
            }

            var doc = uiDoc.Document;
            var tags = SelectedKeys != null
                ? TagDiscoveryService.FindTagsForSelection(doc, view, SelectedKeys)
                : TagDiscoveryService.FindAllManagedTagsInView(doc, view);

            if (tags.Count == 0)
            {
                result.ErrorMessage = SelectedKeys != null
                    ? "The selection has no tags that were placed with SmartTags."
                    : "This view has no tags that were placed with SmartTags.";
                return;
            }

            result.TotalTagsFound = tags.Count;
            TagFrameService.Load(doc, view, AdjustmentService.Settings.ResolveTagType(), true);
            Adjust(uiDoc, view, TagAdjustmentService.InPlacementOrder(tags), result);
        }

        protected abstract void Adjust(UIDocument uiDoc, View view, List<IndependentTag> tags, RetagResult result);

        public abstract string GetName();
    }

    public class RetagResult
    {
        public int TotalTagsFound { get; set; }
        public int AdjustedCount { get; set; }
        public int RejectedCount { get; set; }
        public int FailedCount { get; set; }
        public int CollisionCount { get; set; }
        public string FirstError { get; set; }
        public string ErrorMessage { get; set; }

        public bool NeedsAttention => !string.IsNullOrEmpty(ErrorMessage) || FailedCount > 0 || CollisionCount > 0;

        public void AddFailure(string error)
        {
            FailedCount++;
            FirstError = FirstError ?? error;
        }

        public string GetSummaryMessage()
        {
            if (!string.IsNullOrEmpty(ErrorMessage))
            {
                return ErrorMessage;
            }

            var parts = new List<string>();

            if (AdjustedCount > 0)
            {
                parts.Add($"{AdjustedCount} tag(s) adjusted.");
            }

            if (FailedCount > 0)
            {
                parts.Add($"{FailedCount} could not be adjusted: {FirstError}");
            }

            if (CollisionCount > 0)
            {
                parts.Add($"{CollisionCount} could not avoid collisions.");
            }

            if (RejectedCount > 0)
            {
                parts.Add($"{RejectedCount} kept as before.");
            }

            var unchangedCount = TotalTagsFound - AdjustedCount - RejectedCount - FailedCount;
            if (unchangedCount > 0)
            {
                parts.Add($"{unchangedCount} unchanged.");
            }

            return string.Join(" ", parts);
        }
    }
}
