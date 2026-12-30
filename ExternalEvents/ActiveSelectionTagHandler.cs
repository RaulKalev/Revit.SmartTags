using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SmartTags.Services;
using System;

namespace SmartTags.ExternalEvents
{
    public class ActiveSelectionTagHandler : IExternalEventHandler
    {
        /// <summary>The clicked element (see <see cref="TagTarget.Key"/>).</summary>
        public (ElementId LinkId, ElementId ElementId) ElementToTag { get; set; }
        public TagLayoutSettings Settings { get; set; }
        public bool SkipIfAlreadyTagged { get; set; }

        /// <summary>
        /// Receives a message when a click did not give the expected tag. A normal success shows in the view and is not
        /// reported.
        /// </summary>
        public Action<string, bool> OnStatusMessage { get; set; }

        public void Execute(UIApplication app)
        {
            string problem;
            try
            {
                problem = TagElement(app);
            }
            catch (Exception ex)
            {
                problem = $"Error: {ex.Message}";
            }

            if (problem != null)
            {
                OnStatusMessage?.Invoke(problem, true);
            }
        }

        /// <summary>Tags the clicked element. Returns what went wrong, or null.</summary>
        private string TagElement(UIApplication app)
        {
            var uiDoc = app.ActiveUIDocument;
            if (uiDoc == null)
            {
                return "No active document.";
            }

            var doc = uiDoc.Document;
            var view = doc.ActiveView;
            if (view == null)
            {
                return "No active view.";
            }

            var target = TagTarget.FromKey(doc, ElementToTag);
            if (target == null || Settings == null)
            {
                return "Element not found.";
            }

            if (SkipIfAlreadyTagged &&
                TagExistenceChecker.GetTaggedKeysInView(doc, view, Settings.TagCategoryId).Contains(target.Key))
            {
                return "Element already tagged (skipped).";
            }

            var tagTypeId = Settings.ResolveTagType();
            var tagSymbol = doc.GetElement(tagTypeId) as FamilySymbol;
            TagFrameService.Load(doc, view, tagTypeId, Settings.EnableCollisionDetection);

            using (var transaction = new Transaction(doc, "SmartTags: Active Selection"))
            {
                transaction.Start();

                if (tagSymbol != null && !tagSymbol.IsActive)
                {
                    tagSymbol.Activate();
                    doc.Regenerate();
                }

                TagCollisionDetector collisionDetector = null;
                if (Settings.EnableCollisionDetection)
                {
                    collisionDetector = new TagCollisionDetector(view, Settings.CollisionGapMillimeters);
                    collisionDetector.CollectObstacles(doc);
                }

                var result = TagLayoutService.PlaceNew(doc, view, target, Settings, tagTypeId, collisionDetector, out var error);
                if (result == null)
                {
                    transaction.RollBack();
                    return $"The element could not be tagged: {error ?? "Revit refused the tag."}";
                }

                if (transaction.Commit() != TransactionStatus.Committed)
                {
                    return "Revit did not accept the tag. Nothing was changed.";
                }

                if (!result.TypeApplied)
                {
                    return "The tag kept Revit's default type because the chosen type does not fit the element.";
                }

                return result.CollisionFree ? null : "The tag could not avoid collisions.";
            }
        }

        public string GetName()
        {
            return "SmartTags Active Selection Tag";
        }
    }
}
