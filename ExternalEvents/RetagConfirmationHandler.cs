using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SmartTags.Models;
using SmartTags.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace SmartTags.ExternalEvents
{
    /// <summary>Shows every adjustment in the view and asks whether to keep it.</summary>
    public class RetagConfirmationHandler : RetagHandlerBase
    {
        protected override void Adjust(UIDocument uiDoc, View view, List<IndependentTag> tags, RetagResult result)
        {
            var doc = uiDoc.Document;
            var changingIds = FindTagsThatChange(doc, view, tags, result);
            var changing = tags.Where(tag => changingIds.Contains(tag.Id)).ToList();

            // Only the tags to ask about move; the others are obstacles for them where they are
            var collisionDetector = AdjustmentService.CreateCollisionDetector(doc, view, changing);
            for (int i = 0; i < changing.Count; i++)
            {
                var tag = changing[i];
                var choice = MessageBoxResult.No;

                // Rolling back the group restores a rejected tag exactly, without a trace in the undo list
                using (var group = new TransactionGroup(doc, "SmartTags: " + OperationName))
                {
                    group.Start();

                    var proposal = TryAdjust(doc, view, tag, collisionDetector, result);
                    if (proposal != null)
                    {
                        FocusOnTag(uiDoc, tag.Id);
                        choice = ShowConfirmationDialog(
                            $"Adjustment {i + 1} of {changing.Count}",
                            $"Keep this adjustment?\n\nChanged: {proposal.DescribeChanges(view.ViewDirection)}");
                    }

                    if (choice == MessageBoxResult.Yes)
                    {
                        group.Assimilate();
                        collisionDetector?.AddNewTag(proposal.Bounds);
                        result.AdjustedCount++;
                        result.CollisionCount += proposal.CollisionFree ? 0 : 1;
                        continue;
                    }

                    group.RollBack();
                    result.RejectedCount += proposal != null ? 1 : 0;
                }

                if (choice == MessageBoxResult.Cancel)
                {
                    return;
                }

                collisionDetector?.AddNewTag(collisionDetector.GetTagBounds(tag));
            }
        }

        /// <summary>Adjusts a tag in its own transaction; null when it did not change after all or could not be adjusted.</summary>
        private TagAdjustmentProposal TryAdjust(
            Document doc, View view, IndependentTag tag, TagCollisionDetector collisionDetector, RetagResult result)
        {
            using (var transaction = new Transaction(doc, "SmartTags: Apply Adjustment"))
            {
                transaction.Start();
                try
                {
                    var proposal = AdjustmentService.Adjust(doc, view, tag, collisionDetector);
                    if (transaction.Commit() == TransactionStatus.Committed)
                    {
                        return proposal.IsSignificantChange(view.ViewDirection) ? proposal : null;
                    }

                    result.AddFailure("Revit did not accept the change.");
                }
                catch (Exception ex)
                {
                    result.AddFailure(ex.Message);
                }

                return null;
            }
        }

        /// <summary>Tries all adjustments and undoes them, so that only tags that really change are asked about.</summary>
        private HashSet<ElementId> FindTagsThatChange(Document doc, View view, List<IndependentTag> tags, RetagResult result)
        {
            var changingIds = new HashSet<ElementId>();
            using (var trial = new Transaction(doc, "SmartTags: Find Adjustments"))
            {
                trial.Start();

                var collisionDetector = AdjustmentService.CreateCollisionDetector(doc, view, tags);
                foreach (var tag in tags)
                {
                    try
                    {
                        var proposal = AdjustmentService.Adjust(doc, view, tag, collisionDetector);
                        collisionDetector?.AddNewTag(proposal.Bounds);
                        if (proposal.IsSignificantChange(view.ViewDirection))
                        {
                            changingIds.Add(tag.Id);
                        }
                    }
                    catch (Exception ex)
                    {
                        collisionDetector?.AddNewTag(collisionDetector.GetTagBounds(tag));
                        result.AddFailure(ex.Message);
                    }
                }

                trial.RollBack();
            }

            return changingIds;
        }

        public override string GetName()
        {
            return "SmartTags Retag Confirmation";
        }

        private static void FocusOnTag(UIDocument uiDoc, ElementId tagId)
        {
            try
            {
                uiDoc.Selection.SetElementIds(new List<ElementId> { tagId });
                uiDoc.ShowElements(tagId);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                // The question still makes sense without the zoom
            }
        }

        private static MessageBoxResult ShowConfirmationDialog(string title, string message)
        {
            return MessageBox.Show(
                message,
                title,
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question,
                MessageBoxResult.Yes);
        }
    }
}
