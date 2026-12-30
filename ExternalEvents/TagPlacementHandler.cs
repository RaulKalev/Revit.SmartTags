using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SmartTags.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.ExternalEvents
{
    public class TagPlacementHandler : IExternalEventHandler
    {
        public ElementId CategoryId { get; set; } = ElementId.InvalidElementId;
        public TagLayoutSettings Settings { get; set; }
        public bool IncludeLinks { get; set; }

        /// <summary>The elements to tag (see <see cref="TagTarget.Key"/>), or null for all elements in the view.</summary>
        public IList<(ElementId LinkId, ElementId ElementId)> TargetKeys { get; set; }
        public bool SkipIfAlreadyTagged { get; set; }

        /// <summary>Receives the result; the flag is set when something needs attention.</summary>
        public Action<string, bool> OnStatusMessage { get; set; }

        public void Execute(UIApplication app)
        {
            try
            {
                PlaceTags(app);
            }
            catch (Exception ex)
            {
                OnStatusMessage?.Invoke($"Error: {ex.Message}", true);
            }
        }

        private void PlaceTags(UIApplication app)
        {
            var uiDoc = app.ActiveUIDocument;
            if (uiDoc == null)
            {
                return;
            }

            var doc = uiDoc.Document;
            var view = doc.ActiveView;
            if (view == null || Settings == null || CategoryId == ElementId.InvalidElementId)
            {
                return;
            }

            var tagTypeId = Settings.ResolveTagType();
            var tagSymbol = doc.GetElement(tagTypeId) as FamilySymbol;
            TagFrameService.Load(doc, view, tagTypeId, Settings.EnableCollisionDetection);

            var transactionName = TargetKeys != null ? "SmartTags: Tag Selected" : "SmartTags: Tag All";
            using (var t = new Transaction(doc, transactionName))
            {
                t.Start();

                if (tagSymbol != null && !tagSymbol.IsActive)
                {
                    tagSymbol.Activate();
                    doc.Regenerate();
                }

                var targets = TargetKeys != null
                    ? TargetKeys.Select(key => TagTarget.FromKey(doc, key)).Where(target => target != null).ToList()
                    : TagTarget.CollectInView(doc, view, CategoryId, IncludeLinks);

                // Initialize collision detector once for all elements if enabled
                TagCollisionDetector collisionDetector = null;
                if (Settings.EnableCollisionDetection)
                {
                    collisionDetector = new TagCollisionDetector(view, Settings.CollisionGapMillimeters);
                    // Collect obstacles once before processing elements
                    // Newly created tags will be added as we go
                    collisionDetector.CollectObstacles(doc);
                }

                // Elements that already have a tag of this tag category in the view (collected once)
                var alreadyTagged = SkipIfAlreadyTagged
                    ? TagExistenceChecker.GetTaggedKeysInView(doc, view, Settings.TagCategoryId)
                    : null;

                int taggedCount = 0;
                int collisionCount = 0;
                int skippedCount = 0;
                int wrongTypeCount = 0;
                int failedCount = 0;
                string firstError = null;
                foreach (var target in targets)
                {
                    if (alreadyTagged != null && alreadyTagged.Contains(target.Key))
                    {
                        skippedCount++;
                        continue;
                    }

                    var result = TagLayoutService.PlaceNew(doc, view, target, Settings, tagTypeId, collisionDetector, out var error);
                    if (result == null)
                    {
                        failedCount++;
                        firstError = firstError ?? error;
                        continue;
                    }

                    collisionDetector?.AddNewTag(result.Bounds);
                    taggedCount++;
                    collisionCount += result.CollisionFree ? 0 : 1;
                    wrongTypeCount += result.TypeApplied ? 0 : 1;
                }

                if (t.Commit() != TransactionStatus.Committed)
                {
                    OnStatusMessage?.Invoke("Revit did not accept the tags. Nothing was changed.", true);
                    return;
                }

                OnStatusMessage?.Invoke(
                    BuildMessage(taggedCount, skippedCount, collisionCount, wrongTypeCount, failedCount, firstError),
                    collisionCount + wrongTypeCount + failedCount > 0 || taggedCount + skippedCount == 0);
            }
        }

        private static string BuildMessage(int tagged, int skipped, int collisions, int wrongType, int failed, string firstError)
        {
            if (tagged == 0 && failed == 0)
            {
                return skipped > 0
                    ? $"All {skipped} element(s) are already tagged in this view."
                    : "No taggable elements were found in the active view.";
            }

            // What needs attention comes first: the line is cut off at the end when it does not fit
            var parts = new List<string> { $"Tagged {tagged} element(s)." };
            if (failed > 0)
            {
                parts.Add($"{failed} could not be tagged: {firstError ?? "Revit refused the tag."}");
            }

            if (wrongType > 0)
            {
                parts.Add($"{wrongType} tag(s) kept Revit's default type because the chosen type does not fit the element.");
            }

            if (collisions > 0)
            {
                parts.Add($"{collisions} tag(s) could not avoid collisions.");
            }

            if (skipped > 0)
            {
                parts.Add($"Skipped {skipped} already tagged.");
            }

            return string.Join(" ", parts);
        }

        public string GetName()
        {
            return "SmartTags Tag Placement";
        }
    }

    public enum PlacementDirection
    {
        Right,
        Left,
        Up,
        Down
    }
}
